using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The single path every call-shaped construct takes -- invocations and method calls, object
/// creation, and constructor chains -- so argument-level concerns are added once rather than per
/// call site.
/// </summary>
internal static class ArgumentBinder
{
    internal readonly record struct BoundArguments(
        IReadOnlyList<Expression> Arguments, IReadOnlyList<bool> WrittenRef, IReadOnlyList<EmptySpread> EmptySpreads)
    {
        public IReadOnlyList<ExpressionNode> Written { get; init; } = [];
    }

    /// <summary>
    /// Which arguments were WRITTEN <c>ref</c>, positionally. Kept apart from the bound expressions
    /// because it is not a property of an expression -- the same expression is a different argument
    /// depending on the keyword in front of it. Overload selection reads it, and the call records it
    /// for the rules that judge what was written; emission reads the keyword back off the parameter
    /// that was chosen.
    /// </summary>
    private static IReadOnlyList<bool> RefFlags(ArgumentListNode? argumentList)
    {
        if(argumentList is null)
        {
            return [];
        }

        var flags = new List<bool>(1 + argumentList.Arguments.Length)
        {
            argumentList.Argument is RefArgumentArgumentNode,
        };

        foreach(var argument in argumentList.Arguments)
        {
            flags.Add(argument is RefArgumentArgumentNode);
        }

        return flags;
    }

    /// <summary>
    /// Nothing targets the slots, for a caller with no candidates to read parameters off.
    /// </summary>
    internal static IReadOnlyList<Expression> Bind(
        ArgumentListNode? argumentList, BindingContext ctx, BuilderContext context)
    {
        return BindTargeted(argumentList, targets: null, ctx, context).Arguments;
    }

    /// <summary>
    /// Binds each argument against the target at its position, for a caller whose slots are TYPES rather
    /// than declared parameters: invoking a function-typed value has a signature but no
    /// <see cref="Parameter"/> objects to read one off.
    /// </summary>
    internal static BoundArguments BindTargeted(
        ArgumentListNode? argumentList,
        IReadOnlyList<IMistType>? targets,
        BindingContext ctx,
        BuilderContext context,
        bool settlesMethodGroups = false,
        bool defersLambdas = false,
        bool defersContextual = false,
        PackSlot? absorbing = null,
        IReadOnlyList<bool>? targetFailures = null,
        IReadOnlyList<TypeParameter>? inferredParameters = null,
        TypeResolution? fallbackTarget = null)
    {
        if(argumentList is null)
        {
            return new BoundArguments([], [], []);
        }

        var expressions = argumentList.GetAllExpressions();
        var written = RefFlags(argumentList);
        var bound = new List<Expression>(expressions.Length);
        var boundRefs = new List<bool>(expressions.Length);
        var boundFrom = new List<ExpressionNode>(expressions.Length);
        var emptySpreads = new List<EmptySpread>();

        for(var i = 0; i < expressions.Length; i++)
        {
            if(defersLambdas && expressions[i] is LambdaFormExpressionNode { Lambda: { } lambda })
            {
                bound.Add(new UnboundLambdaExpression(lambda));
                boundRefs.Add(written[i]);
                boundFrom.Add(expressions[i]);
                continue;
            }

            var targetFailed = targetFailures is not null && i < targetFailures.Count
                ? targetFailures[i]
                : fallbackTarget?.IsFailed == true;
            if(defersContextual && !targetFailed && (NeedsTarget(expressions[i]) || ArrayArguments.AwaitsElementType(expressions[i]) || FlagsBinder.AwaitsOverload(expressions[i], ctx, context)))
            {
                bound.Add(new UnboundContextualExpression(expressions[i]));
                boundRefs.Add(written[i]);
                boundFrom.Add(expressions[i]);
                continue;
            }

            var target = targets is not null && i < targets.Count ? targets[i] : fallbackTarget?.Type;
            // A switch must contribute the type of its arms, and an array literal that of its elements, before inference can close the slot.
            var expressionTarget = target is not null
                && inferredParameters is { Count: > 0 }
                && (ValueOf(expressions[i], readCoalescingLeft: true) is { Suffix: [.., SwitchExpressionSuffixPostfixSuffixNode] }
                    || SuppliesElementType(expressions[i], target, inferredParameters, ctx))
                && TypeParameterOccurrences.In(target).Overlaps(inferredParameters)
                    ? null
                    : target;

            // Pushed even when null, so that an enclosing target type stops here rather than
            // reaching an argument it has nothing to say about.
            using(ctx.PushTargetType(expressionTarget, targetFailed))
            using(ctx.PushMethodGroupSettlement(settlesMethodGroups ? ValueOf(expressions[i]) : null))
            {
                var argument = defersContextual && !targetFailed && !written[i]
                    ? ArrayArguments.Bind(expressions[i], ctx, context) ?? BindTupleArgument(expressions[i], ctx, context)
                    : ExpressionBinder.BindExpression(expressions[i], ctx, context);
                Add(
                    written[i] ? Lent(argument, ctx) : argument, target,
                    absorbing is { } slot && slot.Index == i ? slot : null, bound, emptySpreads, context);
                boundRefs.AddRange(Enumerable.Repeat(written[i], bound.Count - boundRefs.Count));
                boundFrom.AddRange(Enumerable.Repeat(expressions[i], bound.Count - boundFrom.Count));

                if(argument is ErrorExpression { Node.Origin: ParsedOrigin { SplitTypeArgumentListEnd: int end } })
                {
                    // Keep argument indices for overload resolution while the rejected type list covers these fragments.
                    while(i + 1 < expressions.Length && expressions[i + 1].Span.Start < end)
                    {
                        i++;
                        bound.Add(new ErrorExpression(expressions[i]));
                        boundRefs.Add(written[i]);
                        boundFrom.Add(expressions[i]);
                    }
                }
            }
        }

        return new BoundArguments(bound, boundRefs, emptySpreads) { Written = boundFrom };
    }

    /// <summary>
    /// Whether an array literal's own elements say what an open <c>K[]</c> is closed at. An element with no type of its own
    /// still needs the target, and inside the method declaring <c>K</c> a composite element may convert to a slot naming it.
    /// </summary>
    private static bool SuppliesElementType(
        ExpressionNode expression, IMistType target, IReadOnlyList<TypeParameter> inferred, BindingContext ctx)
    {
        var element = target;
        while(LiteralBinder.ArrayElementType(element) is { } inner)
        {
            element = inner;
        }

        return !ReferenceEquals(element, target)
            && TypeParameterOccurrences.In(element).Overlaps(inferred)
            && (element is TypeParameter || ctx.EnclosingMethod?.TypeParametersList.Exists(inferred.Contains) != true)
            && PrimaryOf(Unparenthesized(expression)) is ArrayLiteralExpressionPrimaryNode { Elements: not null } literal
            && HasOwnType(literal);
    }

    private static bool HasOwnType(PrimaryNode? value)
    {
        return value switch
        {
            ArrayLiteralExpressionPrimaryNode { Elements: { } elements } => elements.Expressions.Prepend(elements.First).All(hasOwnType),
            TupleLiteralExpressionPrimaryNode tuple => tuple.TupleLiteralElements.Prepend(tuple.Rest).Prepend(tuple.First).All(element => element.Children().OfType<ExpressionNode>().All(hasOwnType)),
            _ => true,
        };

        static bool hasOwnType(ExpressionNode element)
        {
            return element is not LambdaFormExpressionNode && !NeedsTarget(element) && HasOwnType(PrimaryOf(Unparenthesized(element)));
        }
    }

    /// <summary>
    /// A local passed by <c>ref</c> is lent as the slot it was declared as, whatever a <c>??=</c> narrowed its reads to, and
    /// the callee may leave any value of that type in it (ownership-v3 Requirement 7.3), so the narrowing ends here, for
    /// every name of that storage.
    /// </summary>
    private static Expression Lent(Expression argument, BindingContext ctx)
    {
        switch(argument)
        {
            case LocalReferenceExpression { Local: var local } reference:
                BodyScope.Forget(ctx.Scope, local);
                return reference.IsNarrowed ? new LocalReferenceExpression(reference.Node, local) : argument;

            case MemberAccessExpression when StorageRoot(argument) is ({ } holder, _):
                BodyScope.ForgetInside(ctx.Scope, holder);
                return argument;

            default:
                return argument;
        }
    }

    internal static (LocalVariable? Root, bool Whole) StorageRoot(Expression location)
    {
        var whole = true;
        var current = location;

        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            whole = false;
            current = receiver;
        }

        return current is LocalReferenceExpression { Local: var root } ? (root, whole) : (null, whole);
    }

    /// <summary>
    /// The argument position a value pack parameter takes, with the callee's own pack where the slot is
    /// over one and whether the call is still to infer it. A spread there stays a spread, the parameter
    /// being the flat list it stands for; anywhere else a slot typed as the pack's tuple takes the tuple
    /// itself. A callee's own pack accepts the forwarded one for every instantiation only if the
    /// forwarded pack carries each constraint it declares, which is why it is kept.
    /// </summary>
    internal readonly record struct PackSlot(int Index, TypeParameter? Own, bool Inferring);

    private static PostfixNode? ValueOf(SyntaxNode argument, bool readCoalescingLeft = false)
    {
        PostfixNode? value = null;
        var node = argument;

        while(node is not null)
        {
            value = node as PostfixNode ?? value;

            if(readCoalescingLeft && node is VoidCoalescingNode coalescing)
            {
                node = coalescing.Left;
                continue;
            }

            var children = node.Children().Where(child => child is not null).Take(2).ToList();
            node = children.Count == 1 ? children[0] : null;
        }

        return value;
    }

    internal static Expression BindUnsettledTuple(
        TupleLiteralExpressionPrimaryNode tuple, BindingContext ctx, BuilderContext context, bool deferOtherContexts = true)
    {
        return LiteralBinder.BindTupleLiteral(tuple, ctx, context, element => BindTupleElement(element, ctx, context, deferOtherContexts));
    }

    internal static TupleArgumentConversion.Trials TupleTrials(BindingContext ctx, BuilderContext context)
    {
        return new(new LambdaTrials(ctx, context), new ContextualExpressionTrials(ctx, context), context.Resolver.ConstructTask);
    }

    internal static TupleLiteralExpressionPrimaryNode? TupleOperand(UnaryNode operand)
    {
        return operand is PostfixExpressionUnaryNode { Primary: { Suffix.IsDefaultOrEmpty: true } postfix }
            ? postfix.Target switch
            {
                TupleLiteralExpressionPrimaryNode tuple => tuple,
                ParenthesizedExpressionPrimaryNode parenthesized =>
                    PrimaryOf(Unparenthesized(parenthesized.Inner)) as TupleLiteralExpressionPrimaryNode,
                _ => null,
            }
            : null;
    }

    private static Expression BindTupleArgument(
        ExpressionNode expression, BindingContext ctx, BuilderContext context, bool deferOtherContexts = true)
    {
        return PrimaryOf(Unparenthesized(expression)) is TupleLiteralExpressionPrimaryNode tuple
            ? BindUnsettledTuple(tuple, ctx, context, deferOtherContexts)
            : ExpressionBinder.BindExpression(expression, ctx, context);
    }

    internal static Expression BindTupleElement(
        ExpressionNode element, BindingContext ctx, BuilderContext context, bool deferOtherContexts = true)
    {
        var inner = Unparenthesized(element);
        if(inner is LambdaFormExpressionNode { Lambda: { } lambda })
        {
            var natural = LambdaTrials.NaturalType(lambda, ctx, context);
            if(deferOtherContexts || natural is not null)
            {
                return new UnboundLambdaExpression(lambda, natural);
            }
        }

        if(deferOtherContexts && NeedsTarget(inner))
        {
            return new UnboundContextualExpression(inner);
        }

        if(!deferOtherContexts)
        {
            return BindTupleArgument(element, ctx, context, deferOtherContexts: false);
        }

        using(ctx.PushMethodGroupSettlement(ValueOf(inner)))
        {
            return BindTupleArgument(element, ctx, context);
        }
    }

    internal static ExpressionNode Unparenthesized(ExpressionNode expression)
    {
        while(PrimaryOf(expression) is ParenthesizedExpressionPrimaryNode parenthesized)
        {
            expression = parenthesized.Inner;
        }

        return expression;
    }

    internal static Expression? Deferred(ExpressionNode expression)
    {
        return expression is LambdaFormExpressionNode { Lambda: { } lambda } ? new UnboundLambdaExpression(lambda)
            : NeedsTarget(expression) || ArrayArguments.AwaitsElementType(expression) ? new UnboundContextualExpression(expression)
            : null;
    }

    internal static bool NeedsTarget(ExpressionNode expression)
    {
        return PrimaryOf(expression) switch
        {
            TargetTypedNewExpressionPrimaryNode or TargetTypedNewExpressionNoArgsPrimaryNode or DefaultLiteralExpressionPrimaryNode => true,
            ArrayLiteralExpressionPrimaryNode { Elements: null } => true,
            ParenthesizedExpressionPrimaryNode parenthesized => NeedsTarget(parenthesized.Inner),
            _ => false,
        };
    }

    internal static ArgumentListNode? TargetTypedArguments(ExpressionNode expression)
    {
        return (PrimaryOf(Unparenthesized(expression)) as TargetTypedNewExpressionPrimaryNode)?.Arguments;
    }

    internal static PrimaryNode? PrimaryOf(ExpressionNode expression)
    {
        return expression.AsAssignmentOrNull() is { Group0: null } bare
            && AssignmentTargets.BarePostfix(bare.Target) is { Suffix.IsDefaultOrEmpty: true } value
                ? value.Target
                : null;
    }

    /// <summary>
    /// One argument, or the several a spread stands for. Expanded HERE rather than where the suffix
    /// was bound, because how many slots it owes is the call's question: everything downstream --
    /// arity, overload choice, inference -- counts arguments, and a spread that reached any of them
    /// unexpanded would count as one.
    /// </summary>
    private static void Add(
        Expression argument, IMistType? target, PackSlot? absorbing, List<Expression> bound, List<EmptySpread> emptySpreads,
        BuilderContext context)
    {
        if(argument is not SpreadExpression spread)
        {
            bound.Add(argument);
            return;
        }

        // A pack spread into a slot declared as THAT pack is proven for every instantiation, so it
        // survives unexpanded: there is nothing to expand it into yet and nothing that needs it to
        // be. Forwarding `args...` into a function whose parameter list is TArgs is the case, and
        // it is the one spread whose correctness does not depend on the arity being known.
        if(ProvenAgainst(spread.Operand.Type, target, absorbing))
        {
            bound.Add(target is SpreadType || absorbing is not null ? spread : spread.Operand);
            return;
        }

        if(Structural(spread.Operand.Type) is not { } elements)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnprovableSpread, spread.Node, null, DiagnosticSnapshot.Type(spread.Operand.Type, spread.Operand.Type.Name));
            bound.Add(argument);
            return;
        }

        if(elements.Count == 0)
        {
            if(!IsPlace(spread.Operand))
            {
                emptySpreads.Add(new EmptySpread(bound.Count, spread));
            }

            return;
        }

        var tuple = elements.Count > 1 && !IsPlace(spread.Operand)
            ? new SpreadSourceExpression(spread.Node, spread.Operand)
            : spread.Operand;

        // Named positionally, which is how a tuple's elements are reachable and therefore what the
        // expansion emits as.
        for(var i = 0; i < elements.Count; i++)
        {
            var receiver = i > 0 && tuple is SpreadSourceExpression source ? new SpreadSourceReadExpression(spread.Node, source) : tuple;
            var name = TupleType.PositionalName(i + 1);
            var element = TypeMemberLookup.Find(spread.Operand.Type, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
            bound.Add(new MemberAccessExpression(spread.Node, receiver, name, elements[i], member: element));
        }
    }

    private static bool IsPlace(Expression operand)
    {
        return operand switch
        {
            LocalReferenceExpression or FieldReferenceExpression => true,
            MemberAccessExpression { Member: FieldResult, IsConditional: false, IsFailed: false, Receiver: var receiver } =>
                receiver is ThisExpression or TypeReferenceExpression || IsPlace(receiver),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the spread's operand and the slot it fills are the same pack, which is what makes an
    /// unknown length harmless: however many the pack turns out to hold, the slot holds that many.
    /// </summary>
    private static bool ProvenAgainst(IMistType operand, IMistType? target, PackSlot? absorbing)
    {
        return Pack(operand) is { } spreadPack
            && target is not null
            && Pack(target) is { } targetPack
            && (ReferenceEquals(spreadPack, targetPack) || (absorbing is { Inferring: true, Own: { } inferred } && ReferenceEquals(targetPack, inferred)))
            && (absorbing?.Own is not { } own || Carries(spreadPack, own));
    }

    private static bool Carries(TypeParameter forwarded, TypeParameter destination)
    {
        return ReferenceEquals(forwarded, destination)
            || destination.ConstraintsList.TrueForAll(required => forwarded.ConstraintsList.Exists(held => Same(held, required)));
    }

    private static bool Same(TypeParameterConstraint held, TypeParameterConstraint required)
    {
        return (held, required) switch
        {
            (TypeConstraint left, TypeConstraint right) => ConversionRelation.IsIdentity(left.ConstraintType, right.ConstraintType),
            (ConstructorConstraint left, ConstructorConstraint right) => left.ParameterTypes.Count == right.ParameterTypes.Count
                && left.ParameterTypes.Zip(right.ParameterTypes).All(pair => ConversionRelation.IsIdentity(pair.First, pair.Second)),
            (KeywordConstraint left, KeywordConstraint right) => left.Kind == right.Kind,
            _ => false,
        };
    }

    /// <summary>
    /// The pack a type stands for, whether written as the tuple a value pack has or as a bare
    /// spread.
    /// </summary>
    private static TypeParameter? Pack(IMistType type)
    {
        var spread = type switch
        {
            TupleType { ElementTypes: [SpreadType only] } => only,
            SpreadType bare => bare,
            _ => null,
        };

        return spread?.Operand as TypeParameter;
    }

    /// <summary>
    /// The element types a spread stands for, or null where the operand has no fixed shape -- an
    /// unbound pack among them being the case that matters, since its length is exactly what is not
    /// yet known.
    /// </summary>
    private static IReadOnlyList<IMistType>? Structural(IMistType type)
    {
        var elements = type switch
        {
            NamedTupleType named => named.Underlying.ElementTypes,
            TupleType tuple => tuple.ElementTypes,
            _ => null,
        };

        return elements is not null && !elements.Any(e => e is SpreadType) ? elements : null;
    }

    /// <summary>
    /// Each argument targets its parameter's type where <paramref name="candidates"/> holds exactly one
    /// member of the right arity. The target is substituted against <paramref name="receiverConstructed"/>
    /// and any <paramref name="typeArguments"/> the call states, so target-typed forms such as the void
    /// literal, and a lambda's parameters, read the slot's CLOSED type. A
    /// homogeneous params slot targets what it collects with its ELEMENT type: every argument once the
    /// count says the call is in expanded form, and a lambda always, since a lambda is never the array.
    /// </summary>
    internal static BoundArguments Bind<T>(
        ArgumentListNode? argumentList,
        IReadOnlyList<T> candidates,
        BindingContext ctx,
        BuilderContext context,
        ConstructedType? receiverConstructed = null,
        IReadOnlyDictionary<Method, IReadOnlyList<ConstructedType>>? paths = null,
        IReadOnlyList<IMistType>? typeArguments = null,
        Func<IOverload, IReadOnlyList<IMistType>?>? statedFor = null,
        IMistType? sourceReceiver = null)
        where T : Method
    {
        var count = argumentList?.GetAllExpressions().Length ?? 0;
        var interner = context.ProgramModel.TypeInterner;
        var sole = SoleByArity(candidates, count, typeArguments, statedFor);
        var substitution = TypeSubstitution.ForPath(
            receiverConstructed, sole is not null && paths is { } reached ? reached.GetValueOrDefault(sole) : null, interner);
        substitution = sole is null
            ? substitution.WithAssociatedTypes(sourceReceiver, interner)
            : substitution.WithAssociatedTypes(sourceReceiver, sole, interner);

        if(sole is not null && (statedFor?.Invoke(sole) ?? typeArguments) is { } stated)
        {
            substitution = substitution.Extend(TypeSubstitution.ForMethod(sole, stated));
        }

        var targets = sole is null ? null : Targets(sole.ParametersList, argumentList, substitution, interner);
        var targetFailures = sole is null
            ? null
            : Enumerable.Range(0, count).Select(index => sole.ParametersList[ValuePack.SlotOf(sole.ParametersList, count, index)].IsFailed).ToArray();

        var settled = sole is null
            || (typeArguments is null && sole.TypeParametersList.Count > 0);

        var bound = BindTargeted(
            argumentList, targets, ctx, context,
            settlesMethodGroups: settled,
            defersLambdas: settled && candidates.Count > 0,
            defersContextual: candidates.Count > 0 && (sole is null || (typeArguments is null && sole.TypeParametersList.Count > 0)),
            absorbing: sole is null ? null : Absorbing(sole, inferring: typeArguments is null),
            targetFailures: targetFailures,
            inferredParameters: typeArguments is null ? sole?.TypeParametersList : null);

        return sole is null && candidates.Count > 1
            && PositionArguments.IsChosenHere(candidates.Select(candidate => candidate.Modifiers))
                ? bound with { Arguments = PositionArguments.Choose(bound.Arguments, bound.WrittenRef, ctx, context, choose) }
                : bound;

        object? choose(IReadOnlyList<Expression> arguments)
        {
            return ArrayArguments.Choose(arguments, argumentList, ctx, context, (tried, retypesArrays) => OverloadResolution.Select<Method>(
                candidates, tried, receiverConstructed, typeArguments, interner, bound.WrittenRef, paths,
                new LambdaTrials(ctx, context, candidates.Any(ClrCatch.Is)), new ContextualExpressionTrials(ctx, context), context.Resolver.ConstructTask,
                statedFor, sourceReceiver: sourceReceiver, retypesArrays: retypesArrays, readsEnums: !ctx.Enums.IsWithheld)).Choice.Selected;
        }
    }

    private static PackSlot? Absorbing(Method sole, bool inferring)
    {
        return ValuePack.FlattenedSlot(sole.ParametersList) is { } flattened
            && ValuePack.PackParameterOf(sole.ParametersList[flattened]) is { } pack
                ? new PackSlot(flattened, sole.TypeParametersList.Contains(pack) ? pack : null, inferring)
                : null;
    }

    /// <summary>
    /// The arguments the call left unsettled, bound against the parameter the chosen overload gives each: a lambda
    /// exactly as if that overload had been the only candidate, and a group by <see cref="MethodGroupConversion"/>.
    /// Where nothing was chosen the selection has reported why, so an argument still unbound is left as a failure
    /// rather than bound against nothing.
    /// </summary>
    internal static IReadOnlyList<Expression> Settle(
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter>? parameters,
        TypeSubstitution substitution,
        BindingContext ctx,
        BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var effective = parameters is null ? null : ValuePack.Expand(parameters, substitution, interner);
        var contextuallyBound = arguments.Select((argument, i) =>
        {
            if(argument is ArrayLiteralExpression literal)
            {
                return ArrayArguments.Settle(literal, ArrayTargets(effective, arguments.Count, i), ctx, context);
            }

            if(argument is MethodGroupExpression || (argument is not (TupleLiteralExpression or SwitchExpression) && !TupleArgumentConversion.IsDeferred(argument)))
            {
                return argument;
            }

            if(effective is null || effective.Count == 0)
            {
                return argument is UnboundLambdaExpression or UnboundContextualExpression ? new ErrorExpression(argument.Node) : argument;
            }

            var slot = ValuePack.SlotOf(effective, arguments.Count, i);
            var parameter = effective[slot];
            var target = ValuePack.ElementOf(parameter) is { } element
                && (arguments.Count != effective.Count || argument is UnboundLambdaExpression or TupleLiteralExpression)
                    ? element
                    : parameter.Type;

            if(argument is TupleLiteralExpression tuple)
            {
                var settled = TupleArgumentConversion.IsDeferred(tuple)
                    ? LiteralBinder.SettleTupleValue(tuple, target, ctx, context, parameter.IsFailed) : tuple;
                return parameter.Modifier.IsRef ? settled : TupleLiteralSlots.Entering(settled, target, interner, substitution);
            }

            if(argument is SwitchExpression)
            {
                return parameter.Modifier.IsRef ? argument : TupleLiteralSlots.Entering(argument, target, interner, substitution);
            }

            if(argument is not UnboundLambdaExpression lambda)
            {
                return ContextualExpressionTrials.BindAgainst((UnboundContextualExpression)argument, target, ctx, context, parameter.IsFailed);
            }

            var bound = !parameter.IsFailed && ContextualLambdaTarget.Of(target, interner) is { ReturnType: ErrorType } shape && !arguments.Any(PriorFailure.Of)
                ? LambdaBinder.BindWithParameters(lambda.Lambda, shape.ParameterTypes, ctx, context)
                : LambdaTrials.BindAgainst(lambda, target, ctx, context, parameter.IsFailed);

            if(bound is LambdaExpression { IsAsync: true } built && parameters!.Count == effective.Count
                && ContextualLambdaTarget.Of(parameters[slot].Type, interner)?.ReturnType is TypeParameter)
            {
                built.ResultInferred = true;
            }

            return bound;
        }).ToList();

        var placed = effective is { Count: > 0 } ? SpreadPlaces.Lent(contextuallyBound, effective) : contextuallyBound;
        return MethodGroupConversion.Settle(placed, effective, TypeSubstitution.Empty, context, ctx.Scope);
    }

    private static List<IMistType> ArrayTargets(
        IReadOnlyList<Parameter>? parameters, int count, int index)
    {
        if(parameters is not { Count: > 0 } || parameters[ValuePack.SlotOf(parameters, count, index)] is not { Modifier.IsRef: false } parameter)
        {
            return [];
        }

        var element = ValuePack.ElementOf(parameter);
        return element is null ? [parameter.Type] : count == parameters.Count ? [parameter.Type, element] : [element];
    }

    /// <summary>
    /// The parameters of the one candidate taking this many arguments, and as many type arguments as the
    /// call states, or null where none or several do. Several cannot be narrowed here: choosing between
    /// them needs the argument types, which are what this is about to produce. An argument that cannot be
    /// bound WITHOUT a target therefore survives untyped and the selection settles it -- a method group
    /// (<see cref="MethodGroupConversion"/>), lambda (<see cref="UnboundLambdaExpression"/>), or contextual
    /// value (<see cref="UnboundContextualExpression"/>), which a
    /// sole GENERIC candidate leaves untyped too, its parameter types waiting on the type arguments.
    /// </summary>
    private static T? SoleByArity<T>(
        IReadOnlyList<T> candidates, int argumentCount, IReadOnlyList<IMistType>? typeArguments,
        Func<IOverload, IReadOnlyList<IMistType>?>? statedFor)
        where T : Method
    {
        T? sole = null;

        foreach(var candidate in candidates)
        {
            if(!Fills(candidate.ParametersList, argumentCount)
                || ((statedFor?.Invoke(candidate) ?? typeArguments) is { } stated && candidate.TypeParametersList.Count != stated.Count))
            {
                continue;
            }

            if(sole is not null)
            {
                return null;
            }

            sole = candidate;
        }

        return sole;
    }

    private static bool Fills(IReadOnlyList<Parameter> parameters, int argumentCount)
    {
        return parameters.Count == argumentCount
            || ((ValuePack.FlattenedSlot(parameters) is not { } flattened || ValuePack.ElementOf(parameters[flattened]) is not null)
                && ValuePack.AcceptsCount(parameters, argumentCount));
    }

    private static List<IMistType> Targets(
        IReadOnlyList<Parameter> parameters, ArgumentListNode? argumentList, TypeSubstitution substitution, TypeInterner interner)
    {
        if(argumentList is null)
        {
            return [];
        }

        var expressions = argumentList.GetAllExpressions();
        var targets = new List<IMistType>(expressions.Length);
        var effective = ValuePack.Expand(parameters, substitution, interner);
        if(!ValuePack.AcceptsCount(effective, expressions.Length))
        {
            return [];
        }

        for(var i = 0; i < expressions.Length; i++)
        {
            var parameter = effective[ValuePack.SlotOf(effective, expressions.Length, i)];
            var target = ValuePack.ElementOf(parameter) is { } element
                && (expressions.Length != effective.Count || expressions[i] is LambdaFormExpressionNode
                    || PrimaryOf(Unparenthesized(expressions[i])) is TupleLiteralExpressionPrimaryNode)
                    ? element
                    : parameter.Type;

            targets.Add(target);
        }

        return targets;
    }
}