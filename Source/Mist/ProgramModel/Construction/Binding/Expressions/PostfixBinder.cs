using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PostfixBinder
{
    internal static Expression BindPostfix(PostfixNode node, BindingContext ctx, BuilderContext context)
    {
        Expression result;
        IReadOnlyList<SlotCapture> owed = [];
        var increment = Array.FindIndex([.. node.Suffix], suffix => suffix is IncrementSuffixPostfixSuffixNode);
        var primaryTarget = node.Suffix.Length == 0 ? ctx.TargetType : ResultPropagationBinder.ProjectionTarget(node, ctx);
        using(increment >= 0
            ? ctx.PushWriteTarget(AssignmentTargets.AccessNodeBefore(node, increment), StorageAccess.ReadWrite)
            : ctx.PushWriteTarget(ctx.WriteTargetNode, ctx.WriteAccess))
        {
            using(ctx.PushTargetType(increment >= 0 ? null : primaryTarget, node.Suffix.Length == 0 && ctx.TargetTypeIsFailed))
            {
                result = node is { Target: GenericTypeMemberAccessExpressionPrimaryNode closed, Suffix: [InvocationSuffixPostfixSuffixNode, ..] }
                    ? GenericTypeMemberBinder.BindCallee(closed, ctx, context, out owed)
                    : ExpressionBinder.BindPrimary(node.Target, ctx, context);
            }

            for(var i = 0; i < node.Suffix.Length; i++)
            {
                if(node.Suffix[i] is IncrementSuffixPostfixSuffixNode suffix)
                {
                    result = CompoundAssignmentBinder.BindIncrement(suffix, result, suffix.Operator.Lexeme, IncrementForm.Postfix, ctx, context);
                    continue;
                }

                using(ctx.PushTargetType(i == node.Suffix.Length - 1 ? ctx.TargetType : null, i == node.Suffix.Length - 1 && ctx.TargetTypeIsFailed))
                {
                    result = BindPostfixSuffix(node.Suffix[i], result, ctx, context, i == 0 ? owed : []);
                }
            }
        }

        // A group is born inside this walk, so this is the last point that still knows one went
        // unconsumed -- unless an enclosing call has yet to choose the overload that would consume it,
        // which is what the context's settled postfix says: this one, or the one inside these
        // parentheses, the only way a group can leave a nested postfix unconverted. Left to the emitter it
        // would surface as MethodGroupReachedEmission, which blames the compiler for what is a gap in the
        // frontend.
        if(result is MethodGroupExpression group)
        {
            if(group.Candidates.Count > 0 && group.Candidates.All(LocalFunctionBinder.IsRejected))
            {
                return new ErrorExpression(group.Node, [group]);
            }

            if(ReferenceEquals(ctx.SettledMethodGroup, node) || node is { Suffix.Length: 0, Target: ParenthesizedExpressionPrimaryNode })
            {
                return group;
            }

            if(MethodGroupConversion.Convert(group, ctx.TargetType, context, out var ambiguous, ctx.Scope) is { } converted)
            {
                return converted;
            }

            ProjectedWithholding.Report(context.Diagnostics,
                ambiguous ? ProgramModelDiagnostics.MethodGroupAmbiguous : ProgramModelDiagnostics.MethodGroupNotConverted,
                group.Node, ProjectedWithholding.Frames(group, ctx.Scope, context.ProgramModel.TypeInterner), new NameValue(group.MemberName));

            return new ErrorExpression(group.Node);
        }

        return TypeNameValues.AsValue(result, context);
    }

    /// <summary>
    /// A call that states its type arguments on an UNQUALIFIED name, which the grammar makes a
    /// primary rather than a postfix suffix. The same group, the same arguments and the same
    /// selection as the qualified form; only the shape reaching the binder differs.
    /// </summary>
    internal static Expression BindGenericInvocation(
        GenericInvocationExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var name = node.Name.Lexeme;
        var found = ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node));

        if(found is not MethodGroupResult { Methods.Count: > 0 } group)
        {
            ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.UnresolvedIdentifier, node,
                ProjectedWithholding.Frames(ctx.Scope, name), new NameValue(name));
            return new ErrorExpression(node);
        }

        var member = StatedMethodArguments.Bind(
            new MethodGroupExpression(node, null, name, group.Methods, null) { Paths = group.Paths },
            node.TypeArgs, name, node, ctx, context);
        return BindInvocation(node, member, node.Arguments,
            (member as MethodGroupExpression)?.StatedTypeArguments, ctx, context);
    }

    /// <summary>
    /// A name with type arguments and no call after it, which the grammar admits only where an expression
    /// ends. A method is the group with its arguments stated, left for the position's function type to
    /// convert; anything else so written can only be a constructed type named as a value.
    /// </summary>
    internal static Expression BindGenericName(
        GenericNameExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var name = node.Name.Lexeme;

        if(ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node)) is MethodGroupResult { Methods.Count: > 0 } group)
        {
            return StatedMethodArguments.Bind(
                new MethodGroupExpression(node, null, name, group.Methods, null) { Paths = group.Paths },
                node.TypeArgs, name, node, ctx, context);
        }

        var definition = context.Resolver.ResolveGenericDefinition(name, node.TypeArgs, ctx.Scope, node);

        if(definition is ErrorType)
        {
            return new ErrorExpression(node);
        }

        var typeArgs = context.Resolver.BindPack(definition, context.Resolver.ResolveTypeArguments(node.TypeArgs, ctx.Scope, definition), node);
        var enclosing = context.Resolver.EnclosingConstruction(definition, ctx.Scope);
        if(definition is not TypeAlias)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, typeArgs, node, enclosing, ctx.Scope);
        }

        var type = definition is TypeAlias alias
            ? context.Resolver.ExpandAlias(alias, typeArgs, node, ctx.Scope)
            : context.Resolver.Construct(definition, typeArgs, ctx.Scope, enclosing);

        return new TypeLiteralExpression(node, type, context.Resolver.LookupWellKnown(WellKnownTypes.Type));
    }

    private static Expression BindPostfixSuffix(
        PostfixSuffixNode suffix, Expression receiver, BindingContext ctx, BuilderContext context, IReadOnlyList<SlotCapture> owed)
    {
        switch(suffix)
        {
            case GenericMethodGroupSuffixPostfixSuffixNode stated:
                return StatedMethodArguments.Bind(
                    BindMemberAccess(suffix, receiver, stated.Name.Lexeme, ctx, context), stated.TypeArgs, stated.Name.Lexeme, suffix, ctx, context);

            case InvocationSuffixPostfixSuffixNode invocation:
                return BindInvocation(suffix, receiver, invocation.Arguments, null, ctx, context, captures: owed);

            case MemberAccessSuffixPostfixSuffixNode memberAccess:
                return BindMemberAccess(suffix, receiver, memberAccess.Name.Lexeme, ctx, context);

            case MethodCallSuffixPostfixSuffixNode methodCall:
                {
                    var memberExpr = BindMemberAccess(suffix, receiver, methodCall.Name.Lexeme, ctx, context);
                    if(methodCall.TypeArgs is { } stated)
                    {
                        memberExpr = StatedMethodArguments.Bind(memberExpr, stated, methodCall.Name.Lexeme, suffix, ctx, context);
                    }

                    return BindInvocation(suffix, memberExpr, methodCall.Arguments,
                        (memberExpr as MethodGroupExpression)?.StatedTypeArguments, ctx, context);
                }

            case OptionalMemberAccessSuffixPostfixSuffixNode optionalMemberAccess:
                return BindConditionalAccess(suffix, receiver, optionalMemberAccess.Name.Lexeme, ctx, context);

            case OptionalMethodCallSuffixPostfixSuffixNode optionalMethodCall:
                {
                    var memberExpr = BindConditionalAccess(
                        suffix, receiver, optionalMethodCall.Name.Lexeme, ctx, context);
                    if(optionalMethodCall.TypeArgs is { } stated)
                    {
                        memberExpr = StatedMethodArguments.Bind(memberExpr, stated, optionalMethodCall.Name.Lexeme, suffix, ctx, context);
                    }

                    return BindInvocation(suffix, memberExpr, optionalMethodCall.Arguments,
                        (memberExpr as MethodGroupExpression)?.StatedTypeArguments, ctx, context);
                }

            case IndexSuffixPostfixSuffixNode indexSuffix:
                return IndexBinder.Bind(indexSuffix, receiver, ctx, context);

            case PropagationSuffixPostfixSuffixNode:
                return ResultPropagationBinder.Bind(suffix, receiver, ctx, context);

            case SpreadSuffixPostfixSuffixNode:
                return new SpreadExpression(suffix, receiver, receiver.Type);

            case SwitchExpressionSuffixPostfixSuffixNode switchSuffix:
                return BindSwitch(switchSuffix, receiver, ctx, context);

            default:
                return new UnresolvedExpression(suffix);
        }
    }

    internal static Expression BindInvocation(
        Storm.Runtime.SyntaxNode node,
        Expression receiver,
        ArgumentListNode? arguments,
        IReadOnlyList<IMistType>? typeArguments,
        BindingContext ctx,
        BuilderContext context,
        bool isImplicit = false,
        IReadOnlyList<SlotCapture>? captures = null)
    {
        var group = receiver as MethodGroupExpression ?? Callability.ExtensionMethods(receiver, ctx, context);

        if(group is null)
        {
            return BindFunctionInvocation(node, receiver, arguments, ctx, context, captures ?? []);
        }

        if(group.Candidates.Count > 0 && group.Candidates.All(LocalFunctionBinder.IsRejected))
        {
            var (retained, _) = ArgumentBinder.Bind(arguments, group.Candidates, ctx, context, group.ReceiverConstructed, group.Paths);
            group.SettleStated(null);
            return new ErrorExpression(node, [receiver, .. retained]);
        }

        var statedFor = group.StatedPerCandidate is null ? null : (Func<IOverload, IReadOnlyList<IMistType>?>)(candidate => group.StatedArgumentsFor((Method)candidate));
        var sourceReceiver = group.BoundReceiverType ?? group.Receiver?.Type;
        var (bound, writtenRef) = ArgumentBinder.Bind(
            arguments, group.Candidates, ctx, context, group.ReceiverConstructed, group.Paths, typeArguments, statedFor, sourceReceiver);
        var interner = context.ProgramModel.TypeInterner;
        var slots = new SlotInference(interner, arguments?.GetAllExpressions() ?? []);

        var choice = OverloadResolution.Select(
            group.Candidates, bound, group.ReceiverConstructed, typeArguments, interner,
            writtenRef, group.Paths, new LambdaTrials(ctx, context, group.Candidates.Any(ClrCatch.Is)), new ContextualExpressionTrials(ctx, context),
            context.Resolver.ConstructTask, statedFor, slots, sourceReceiver);

        group.SettleStated(choice.Selected);

        if(slots.RefuseCall(choice, group.Receiver, node, context))
        {
            return new ErrorExpression(node, [receiver, .. bound]);
        }

        if(choice.Selected is not { } selected)
        {
            return DefaultOverloads.Refusal(node, group, choice.Ambiguous, bound) ?? OverloadFailure.Retain(
                choice, group.Candidates, bound,
                $"method '{group.MemberName}'", node, context.Diagnostics, [receiver, .. bound],
                ProjectedWithholding.Frames(group, ctx.Scope, interner));
        }

        var receiverPath = group.Paths?.GetValueOrDefault(selected) ?? [];
        var statedCaptures = group.StatedCapturesFor(selected);
        var inferredCaptures = slots.CapturesOf(selected);
        var defaultClosing = selected.DefaultClosing;
        selected = selected.DefaultDeclaration ?? selected.ConstraintDeclaration ?? selected;
        bound = ArgumentBinder.Settle(bound, selected.ParametersList, choice.Substitution, ctx, context);

        var declaredReturn = ClrInboundLifting.Close(
            selected.Modifiers,
            choice.Substitution.Apply(selected.ReturnType, interner),
            context.Resolver.LookupWellKnown(WellKnownTypes.Void),
            interner);

        var (returnType, catchAdapter) = ClrCatch.Adapt(selected, declaredReturn, context.Resolver.ConstructTask, interner);

        if(group.IsConditional)
        {
            returnType = OptionalLifting.Lift(
                returnType, context.Resolver.LookupWellKnown(WellKnownTypes.Void), interner);
        }

        if(CloneConversionBody.Convert(node, group, selected, ctx, context) is { } conversion)
        {
            return conversion;
        }

        // The receiver's type arguments are already spelled in the receiver expression, and
        // repeating them on the member would be C# for something else entirely.
        var methodTypeArguments = selected.TypeParametersList
            .ConvertAll(parameter => choice.Substitution.Apply(parameter, interner));

        context.ProgramModel.ConstructorConstraintClosures.RecordMethod(selected, methodTypeArguments, choice.Substitution, node, ctx.Scope, catchAdapter?.AdaptedStorage);
        context.ProgramModel.VariadicUses.Record(selected, methodTypeArguments);
        context.ProgramModel.GenericCalls.Record(selected, methodTypeArguments);

        if(TaskResult.IsDrop(selected))
        {
            context.ProgramModel.TaskDrops.RecordDrop(ctx.EnclosingMethod);
        }

        var parameterTypes = selected.ParametersList.ConvertAll(parameter => choice.Substitution.Apply(parameter.Type, interner));
        parameterTypes = ClrInboundLifting.Parameters(selected.ParametersList, parameterTypes, bound, interner);
        var placed = OwnedProvenance.AtParameters(
            context.ProgramModel.Clones, ImplicitConversions.AtParameters(bound, selected, parameterTypes, interner, (ctx.Scope, context)), selected.ParametersList);
        (returnType, var lengths) = ReturnLengths.Close(returnType, placed, selected, arguments?.GetAllExpressions() ?? [], context);

        var callee = group.Receiver is null
            ? new MethodReferenceExpression(node, selected, methodTypeArguments) { DefaultClosing = defaultClosing }
            : (Expression)new MemberAccessExpression(
                node, group.Receiver, group.MemberName, returnType, methodTypeArguments, group.IsConditional,
                member: group.Paths?.ContainsKey(selected) == true ? new MethodGroupResult([selected], group.Paths) : null)
            { BoundReceiverType = group.BoundReceiverType };

        context.ProgramModel.TaskDrops.RecordCall(ctx.EnclosingMethod, selected);

        var invocation = new InvocationExpression(node, callee, placed, returnType, selected, parameterTypes)
        {
            ReceiverPath = receiverPath,
            CatchAdapter = catchAdapter,
            DefaultClosing = defaultClosing,
            IsImplicit = isImplicit,
            ContextTypes = ContextBinding.TypesOf(selected, type => choice.Substitution.Apply(type, interner)),
            Captures = [.. captures ?? [], .. statedCaptures, .. inferredCaptures, .. lengths, .. ReceiverSlots.Used(group.ReceiverCaptures, [returnType, .. parameterTypes])],
            WrittenRef = writtenRef,
            InAsyncContext = ctx.IsAsyncContext,
        };

        return TaskResult.IsDrop(selected) ? invocation : AutoDrop(invocation, ctx, context);
    }

    /// <summary>
    /// A task-returning call in a SYNC context yields its result, with the drop supplied here. The
    /// same call in an async context yields the task and the author drops it, which is the whole of
    /// the difference between the two contexts.
    /// <para>
    /// Keyed on the call's TYPE rather than on the callee being declared async, so a method returning
    /// a task it built itself reads the same as one the transform wrapped -- there is no way to tell
    /// them apart at the call site, and no reason to.
    /// </para>
    /// </summary>
    private static Expression AutoDrop(
        InvocationExpression invocation, BindingContext ctx, BuilderContext context)
    {
        // A POSITION WANTING THE TASK suppresses the insertion as surely as an async context does:
        // `Task<int> t = f();` asks for what f returns, and unwrapping it there would answer with a
        // type the position rejected.
        if(ctx.IsAsyncContext
            || (ctx.TargetType is { } target && TaskResult.IsTask(target))
            || !TaskResult.IsTask(invocation.Type))
        {
            return invocation;
        }

        return BindDrop(invocation.Node, invocation, isImplicit: true, ctx, context);
    }

    /// <summary>
    /// The Drop of a task, which <c>await</c> is sugar for (drop-semantics Req 7.5) and which a sync
    /// context inserts on a task-returning call. Bound as the member call it is, so every rule that
    /// reads a Drop -- the substructural counts, the scope-exit accounting -- sees one node for the
    /// three spellings, and a backend alone decides how its target completes a task. A drop unwraps
    /// exactly one level and is never itself auto-dropped: `await t` on a task of a task yields the
    /// inner task, whichever spelling asked.
    /// </summary>
    internal static Expression BindDrop(
        Storm.Runtime.SyntaxNode node, Expression task, bool isImplicit, BindingContext ctx, BuilderContext context)
    {
        var (found, constructed, _) = MemberResolution.Resolve(
            task.Type, "Drop", MemberVisibility.InstanceOnly, node, context, ctx.Scope);

        if(found is not MethodGroupResult { Methods.Count: > 0 } group)
        {
            return new ErrorExpression(node);
        }

        var callee = new MethodGroupExpression(node, task, "Drop", group.Methods, constructed) { Paths = group.Paths };

        return BindInvocation(node, callee, arguments: null, typeArguments: null, ctx, context, isImplicit);
    }

    /// <summary>
    /// Invoking a VALUE rather than a method group, which resolves no member and chooses no overload:
    /// the receiver's function shape states what the call takes and produces, including the closed
    /// Invoke signature of a nominal CLR delegate. The receiver retains its declared type for emission.
    /// </summary>
    private static Expression BindFunctionInvocation(
        Storm.Runtime.SyntaxNode node,
        Expression receiver,
        ArgumentListNode? arguments,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<SlotCapture> captures)
    {
        if(DelegateShape.Of(receiver.Type) is not { } function)
        {
            var untargeted = ArgumentBinder.Bind(arguments, ctx, context);

            return RetainReceiverFailure(receiver, context.Diagnostics, () => Callability.Refuses(receiver, node, context)
                ? new ErrorExpression(node, [receiver, .. untargeted])
                : new InvocationExpression(node, receiver, untargeted, receiver.Type, null, parameterTypes: null) { Captures = captures }, untargeted);
        }

        var (bound, writtenRef) = ArgumentBinder.BindTargeted(arguments, function.ParameterTypes, ctx, context);

        if(bound.Count != function.ParameterTypes.Count)
        {
            return RetainReceiverFailure(receiver, context.Diagnostics, () =>
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.FunctionCallArityMismatch, node, null, DiagnosticSnapshot.Type(function, function.Name), new QuantityValue(function.ParameterTypes.Count), new QuantityValue(bound.Count));
                return new ErrorExpression(node, [receiver, .. bound]);
            }, bound);
        }

        // Invoking a func VALUE takes the same auto-drop as invoking a method: the rule is about what
        // the call produces and where it sits, and a delegate returning a task is a task-returning
        // call however it was reached.
        var invoke = DelegateShape.InvokeOf(receiver.Type);
        var converted = ImplicitConversions.AtParameters(bound, invoke, function.ParameterTypes, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        var returnType = ClrInboundLifting.Close(
            invoke?.Modifiers ?? default, function.ReturnType,
            context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);

        return AutoDrop(
            new InvocationExpression(node, receiver, converted, returnType, null, function.ParameterTypes)
            {
                InvokeMethod = invoke,
                Captures = captures,
                WrittenRef = writtenRef,
            }, ctx, context);
    }

    /// <summary>
    /// Binds <c>receiver?.member</c>: the member is looked up on the receiver's non-void
    /// PORTION rather than its type, and the result is lifted back to optional, since the
    /// receiver's absence short-circuits into the result. A non-optional receiver projects to
    /// itself and binds as if the access were unconditional -- reporting that misuse is an
    /// analyzer's, as nothing stops the model building.
    /// </summary>
    private static Expression BindConditionalAccessCore(
        Storm.Runtime.SyntaxNode node, Expression receiver, string memberName, BindingContext ctx, BuilderContext context)
    {
        if(!OptionalUnion.AdmitsConditionalAccess(receiver.Type))
        {
            return new MemberAccessExpression(node, receiver, memberName, ErrorType.Instance, isConditional: true);
        }

        var interner = context.ProgramModel.TypeInterner;
        var projected = OptionalLifting.NonVoidPortion(receiver.Type, interner);

        var (found, constructed, reported) = MemberResolution.Resolve(
            projected, memberName, MemberVisibility.InstanceOnly, node, context, ctx.Scope);

        if(found is MethodGroupResult { Methods.Count: > 0 } group)
        {
            return new MethodGroupExpression(
                node, receiver, memberName, group.Methods, constructed, isConditional: true)
            {
                Paths = group.Paths,
                BoundReceiverType = projected,
            };
        }

        if(HiddenOn(constructed, found, StorageAccess.Read, node, context))
        {
            return new MemberAccessExpression(node, receiver, memberName, ErrorType.Instance, isConditional: true, member: found, isFailed: true);
        }

        var substitution = TypeSubstitution.ForMember(constructed, found, interner, projected);
        context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(found, substitution, node, ctx.Scope);
        var resolved = substitution.Apply(MemberTypeOf(found), interner);

        var lifted = OptionalLifting.Lift(
            resolved, context.Resolver.LookupWellKnown(WellKnownTypes.Void), interner);

        return new MemberAccessExpression(
            node, receiver, MemberResolution.StorageName(found, memberName), lifted, isConditional: true, member: found, isFailed: reported)
        { BoundReceiverType = projected };
    }

    /// <summary>
    /// Whether a receiver closed with <c>unknown</c> hides the field or property found on it in the
    /// direction this site uses it, reporting so where it does.
    /// </summary>
    private static bool HiddenOn(
        ConstructedType? constructed, LookupResult found, StorageAccess access, Storm.Runtime.SyntaxNode node, BuilderContext context)
    {
        if(constructed is null
            || found is not (FieldResult or PropertyResult)
            || !UnknownViews.IsClosedWithUnknown(constructed)
            || UnknownViews.Hidden(found, access, constructed, context) is not { } hidden)
        {
            return false;
        }

        UnknownViews.Report(hidden, constructed, node, context);
        return true;
    }

    private static Expression BindMemberAccessCore(Storm.Runtime.SyntaxNode node, Expression receiver, string memberName, BindingContext ctx, BuilderContext context)
    {
        // A namespace is not a value, so `Simpliest.Program` is one qualified name
        // rather than a member access on a receiver. Resolve the qualification instead
        // of folding it, which also keeps the namespace sentinel from surviving into
        // the finished tree.
        if(receiver is NamespaceReferenceExpression namespaceRef)
        {
            return BindQualifiedName(node, namespaceRef, memberName, ctx, context);
        }

        var (found, constructed, reported) = ResolveMember(ref receiver, memberName, node, ctx, context);

        if(found is MethodGroupResult { Methods.Count: > 0 } group)
        {
            var (owned, slots) = ReceiverSlots.Own(receiver, constructed, context.ProgramModel.TypeInterner);
            var (paths, constrained) = ReceiverSlots.Own(receiver, group.Paths, context.ProgramModel.TypeInterner);
            return new MethodGroupExpression(node, receiver, memberName, group.Methods, owned) { Paths = paths, ReceiverCaptures = [.. slots, .. constrained] };
        }

        if(HiddenOn(constructed, found, ctx.AccessAt(node), node, context)
            || (receiver is TypeReferenceExpression reference && RefinementClosings.Refuse(reference.ReferencedType, found, node, context.Diagnostics))
            || (found is ExtensionPropertyResult extension && SlotInference.RefuseUncarriedReceiver(extension.Block, extension.BlockClosing,
                !extension.Property.Modifiers.IsStatic && receiver is not TypeReferenceExpression, node, context)))
        {
            return new MemberAccessExpression(node, receiver, memberName, ErrorType.Instance, member: found, isFailed: true);
        }

        var interner = context.ProgramModel.TypeInterner;
        var substitution = TypeSubstitution.ForMember(constructed, found, interner, receiver.Type);
        context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(found, substitution, node, ctx.Scope);

        if(receiver is not TypeReferenceExpression && InstanceSlotRead.Parameter(found) is { } slot)
        {
            var foundSlot = (TypeResult)found;
            var closing = InstanceSlotRead.Closing(foundSlot, constructed, interner);

            if(InstanceSlotRead.TypeOf(slot, closing) is { } read)
            {
                return new MemberAccessExpression(node, receiver, memberName, read, member: InstanceSlotRead.ThroughReceiver(foundSlot, constructed, interner));
            }
        }

        // C# has no extension property, so this access is not one in the output: it becomes a call
        // to the carrier's generated getter. Reclassified here rather than at emission because the
        // expression's TYPE comes from the property either way, and a node that still said "access"
        // would have to be re-read as a call by everything downstream.
        if(found is ExtensionPropertyResult extensionProperty)
        {
            var propertyType = extensionProperty.BlockClosing is { } blockClosing
                ? blockClosing.Apply(extensionProperty.Property.Type, interner)
                : extensionProperty.Property.Type;

            return new ExtensionPropertyAccessExpression(
                node,
                receiver,
                extensionProperty.Property,
                extensionProperty.Block.CarrierName,
                propertyType)
            {
                Block = extensionProperty.Block,
                BlockClosing = extensionProperty.BlockClosing,
            };
        }

        // DeclaredType and not every resolved type: `Length` on an array is a type PARAMETER, and it
        // reaches C# only as a member access emitting `arr.Length` -- a type reference drops the receiver.
        // Through an instantiation, `Box<int>.Wrapper`, the nested type is carried under it, which the
        // substitution does for a definition exactly as it does for a member's type.
        if(found is TypeResult { Type: DeclaredType nested } typeResult)
        {
            context.ProgramModel.TypeNamings.Record(nested, ctx.Scope, node);
            var carried = receiver is TypeReferenceExpression { ReferencedType: ConstructedType instantiation }
                ? TypeSubstitution
                    .ForPath(instantiation, typeResult.BaseConstructions, context.ProgramModel.TypeInterner)
                    .Apply(nested, context.ProgramModel.TypeInterner)
                : nested;

            if(carried is ConstructedType closing)
            {
                context.ProgramModel.ConstructorConstraintClosures.RecordType(closing.Definition, closing.TypeArguments, node, closing.Enclosing, ctx.Scope);
            }

            return new TypeReferenceExpression(node, carried);
        }

        var (reaching, captures) = found is FieldResult or PropertyResult ? ReceiverSlots.Own(receiver, constructed, context.ProgramModel.TypeInterner) : (constructed, []);
        var (path, reached) = found switch
        {
            FieldResult field => ReceiverSlots.Own(receiver, field.BaseConstructions, interner),
            PropertyResult property => ReceiverSlots.Own(receiver, property.BaseConstructions, interner),
            _ => ([], []),
        };
        var resolved = ClrInboundLifting.Close(
            found,
            (reached.Count == 0
                ? TypeSubstitution.ForMember(reaching, found, interner, receiver.Type)
                : TypeSubstitution.ForPath(reaching, path, interner).WithAssociatedTypes(receiver.Type, interner))
                .Apply(MemberTypeOf(found), interner),
            context.Resolver.LookupWellKnown(WellKnownTypes.Void),
            context.ProgramModel.TypeInterner);

        return new MemberAccessExpression(node, receiver, MemberResolution.StorageName(found, memberName), resolved, member: found, isFailed: reported)
        {
            Captures = ReceiverSlots.Used([.. captures, .. reached], [resolved]),
        };
    }

    /// <summary>
    /// A namespace can only contain types and further namespaces, so the result collapses the
    /// receiver rather than nesting onto it.
    /// </summary>
    private static Expression BindQualifiedName(
        Storm.Runtime.SyntaxNode node, NamespaceReferenceExpression namespaceRef, string memberName, BindingContext ctx, BuilderContext context)
    {
        var result = context.Resolver.LookupQualified(namespaceRef.NamespaceName, memberName);

        if(result is TypeResult named)
        {
            context.ProgramModel.TypeNamings.Record(named.Type, ctx.Scope, node);
        }

        return result switch
        {
            TypeResult type => new TypeReferenceExpression(node, type.Type),
            NamespaceResult ns => new NamespaceReferenceExpression(node, ns.NamespaceName),
            _ => ReportUnresolvedQualification(node, $"{namespaceRef.NamespaceName}.{memberName}", context),
        };
    }

    private static ErrorExpression ReportUnresolvedQualification(
        Storm.Runtime.SyntaxNode node, string qualifiedName, BuilderContext context)
    {
        var segment = node switch
        {
            MemberAccessSuffixPostfixSuffixNode access => access.Name.Span,
            MethodCallSuffixPostfixSuffixNode call => call.Name.Span,
            GenericMethodGroupSuffixPostfixSuffixNode stated => stated.Name.Span,
            _ => node.Span,
        };

        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnresolvedIdentifier, node, segment, null, new NameValue(qualifiedName));
        return new ErrorExpression(node);
    }

    /// <summary>
    /// Reduces a receiver to the type and the visibility to resolve against, and refuses to look
    /// anywhere else: the receiver names the type, so a miss is a miss rather than a reason to widen
    /// the search.
    /// <para>
    /// Naming the type reaches its statics; supplying a value reaches its instance members. C#
    /// rejects the crossings in both directions, and separating them here is what lets the lookup
    /// exclude the wrong ones rather than resolve and then reject them.
    /// </para>
    /// </summary>
    private static MemberResolution.MemberLookup ResolveMember(
        ref Expression receiver, string memberName, Storm.Runtime.SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        if(KeywordTypeMemberLookup.Resolve(receiver, memberName, node, ctx, context) is { } keyword)
        {
            receiver = keyword.Receiver;
            return keyword.Lookup;
        }

        // A dependent parameter named here is a value of its domain, a pack's being Type[], which makes
        // `TArgs.Length` the ordinary array length and `N.ToString()` its domain's member. A newtype's
        // clone reads the same name as the literal closing it, which is that value too.
        if(SlotValueDomain(receiver) is { } domain)
        {
            return MemberResolution.Resolve(
                domain, memberName, MemberVisibility.InstanceOnly, node, context, ctx.Scope,
                allowExtensionProperties: true);
        }

        var isTypeReference = receiver is TypeReferenceExpression;

        var receiverType = receiver is TypeReferenceExpression typeRef
            ? typeRef.ReferencedType
            : receiver.Type;

        var visibility = isTypeReference
            ? MemberVisibility.StaticOnly
            : MemberVisibility.InstanceOnly
            ;

        return MemberResolution.Resolve(
            receiverType, memberName, visibility, node, context, ctx.Scope, allowExtensionProperties: true);
    }

    private static IMistType? SlotValueDomain(Expression receiver)
    {
        return receiver switch
        {
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, Domain: { } domain } } => domain,
            TypeReferenceExpression { ReferencedType: LiftedType { Type: var domain, Value: var value } }
                when DependentDomains.KindOfValue(value) is not null => domain,
            _ => null,
        };
    }

    /// <summary>
    /// No method-group arm: a group has no single type to contribute and is intercepted before this
    /// is reached.
    /// </summary>
    private static IMistType MemberTypeOf(LookupResult found)
    {
        return found switch
        {
            FieldResult field => field.Field.Type,
            PropertyResult property => property.Property.Type,
            EnumMemberResult member => member.DeclaringType,
            TypeResult type => type.Type,
            _ => ErrorType.Instance,
        };
    }
}