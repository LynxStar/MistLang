using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ExpressionBinder
{
    private static readonly HashSet<string> Scalars = [.. WellKnownTypes.PrimitiveTypes
        .Except([WellKnownTypes.Decimal, WellKnownTypes.String, WellKnownTypes.Regex]).Select(type => type.FullyQualifiedName)];

    public static Expression BindExpression(ExpressionNode expression, BindingContext ctx, BuilderContext context)
    {
        // Ahead of the assignment unwrap because a lambda is an Expression ALTERNATIVE rather than
        // something reached through the precedence chain -- the grammar puts it at the loosest binding
        // there is, so `x => a = b` is a lambda whose body assigns and not an assignment of a lambda.
        if(expression is LambdaFormExpressionNode { Lambda: { } lambda })
        {
            return LambdaBinder.Bind(lambda, ctx, context);
        }

        var assignment = expression.AsAssignmentOrNull();
        if(assignment is null)
        {
            return new UnresolvedExpression(expression);
        }

        using var operand = ctx.PushOperand(!FlagsBinder.IsLiteral(expression));

        if(assignment.Group0 is { } assignmentOp)
        {
            if(assignmentOp.Operator.Lexeme == "=:")
            {
                return ExchangeBinder.BindReplace(expression, assignment.Target, assignmentOp.Value, ctx, context);
            }

            var isCoalescing = assignmentOp.Operator.Lexeme == "??=";

            if(assignmentOp.Operator.Lexeme == "=" || isCoalescing)
            {
                Expression target;
                bool rejectedTypeArguments;
                using(ctx.PushWriteTarget(
                    AssignmentTargets.AccessNodeOf(assignment.Target), isCoalescing ? StorageAccess.ReadWrite : StorageAccess.Write))
                {
                    target = OperatorBinder.BindVoidCoalescing(assignment.Target, ctx, context, out rejectedTypeArguments);
                }

                if(rejectedTypeArguments)
                {
                    return target;
                }

                if(target is FlagReadExpression flag)
                {
                    return FlagsBinder.BindChange(expression, flag, assignmentOp.Value, ctx, context);
                }

                // A target takes what the local was declared to hold, whatever a `??=` narrowed its
                // reads to; the narrowing is of the value read back, not of the slot written.
                if(target is LocalReferenceExpression { IsNarrowed: true } narrowedTarget)
                {
                    target = new LocalReferenceExpression(narrowedTarget.Node, narrowedTarget.Local);
                }

                // A coalescing assignment's value fills the target's ABSENCE, so it binds
                // against the non-void portion rather than the optional itself.
                var contextualType = AssignmentTargets.ContextualTypeOf(target);
                var contextualTarget = isCoalescing
                    ? OptionalLifting.NonVoidPortion(contextualType, context.ProgramModel.TypeInterner)
                    : BorrowedElements.CaptureTarget(target) ?? contextualType;

                Expression value;
                using(ctx.PushTargetType(contextualTarget, AssignmentTargets.HasFailedType(target)))
                {
                    value = BindExpression(assignmentOp.Value, ctx, context);
                }

                var valueTarget = target is ErrorExpression ? target.Type : contextualTarget;
                if(!isCoalescing)
                {
                    valueTarget = BorrowedElements.AssignedTarget(target, value) ?? valueTarget;

                    value = NewtypeLiterals.Admit(value, valueTarget, context.ProgramModel.TypeInterner, (ctx.Scope, context))!;
                }

                value = ImplicitConversions.At(value, valueTarget, context.ProgramModel.TypeInterner, (ctx.Scope, context));

                if(!isCoalescing)
                {
                    value = OwnedProvenance.At(context.ProgramModel.Clones, OwnedProvenance.OwnershipOf(target), value);
                }

                return new AssignmentExpression(expression, target, value, AssignmentResultType(target, value, isCoalescing), isCoalescing);
            }

            return CompoundAssignmentBinder.Bind(expression, assignment.Target, assignmentOp.Operator.Lexeme, assignmentOp.Value, ctx, context);
        }

        return OperatorBinder.BindVoidCoalescing(assignment.Target, ctx, context);
    }

    internal static IMistType AssignmentResultType(Expression storage, Expression convertedValue, bool isCoalescing)
    {
        return isCoalescing ? convertedValue.Type : storage.Type;
    }

    internal static Expression BindPrimary(PrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return node switch
        {
            IntegerLiteralExpressionPrimaryNode integer => LiteralBinder.BindIntegerLiteral(
                integer, integer.IntegerLiteral.Lexeme, context),
            HexLiteralExpressionPrimaryNode hex => LiteralBinder.BindIntegerLiteral(hex, hex.HexLiteral.Lexeme, context),
            BinaryLiteralExpressionPrimaryNode binary => LiteralBinder.BindIntegerLiteral(
                binary, binary.BinaryLiteral.Lexeme, context),
            FloatLiteralExpressionPrimaryNode floatLit => LiteralBinder.BindFloatLiteral(
                floatLit, floatLit.FloatLiteral.Lexeme, context),
            StringLiteralExpressionPrimaryNode stringLit => LiteralBinder.BindStringLiteral(
                stringLit, stringLit.StringLiteral.Lexeme, context, ctx.TargetType),
            CharLiteralExpressionPrimaryNode charLit => LiteralBinder.BindCharLiteral(
                charLit, charLit.CharLiteral.Lexeme, context),
            TrueLiteralExpressionPrimaryNode trueLit => LiteralBinder.BindBoolLiteral(trueLit, true, context),
            FalseLiteralExpressionPrimaryNode falseLit => LiteralBinder.BindBoolLiteral(falseLit, false, context),
            ArrayLiteralExpressionPrimaryNode arrayLiteral => LiteralBinder.BindArrayLiteral(arrayLiteral, ctx, context),
            TupleLiteralExpressionPrimaryNode tupleLiteral => LiteralBinder.BindTupleLiteral(tupleLiteral, ctx, context),
            AnonymousTypeExpressionPrimaryNode anonymous => AnonymousObjectBinder.Bind(anonymous, ctx, context),

            IdentifierExpressionPrimaryNode identifier => IdentifierBinder.BindIdentifier(identifier, ctx, context),
            GenericInvocationExpressionPrimaryNode genericInvocation => PostfixBinder.BindGenericInvocation(
                genericInvocation, ctx, context),
            GenericTypeMethodCallExpressionPrimaryNode constructedCall => GenericTypeMemberBinder.BindMethodCall(
                constructedCall, ctx, context),
            GenericTypeMemberAccessExpressionPrimaryNode constructedAccess => GenericTypeMemberBinder.BindMemberAccess(
                constructedAccess, ctx, context),
            GenericNameExpressionPrimaryNode genericName => PostfixBinder.BindGenericName(genericName, ctx, context),

            ParenthesizedExpressionPrimaryNode paren => BindExpression(paren.Inner, ctx, context),
            ArrayCreationExpressionPrimaryNode arrayCreation => BindArrayCreation(arrayCreation, ctx, context),
            StackallocExpressionPrimaryNode allocation => BindStackalloc(allocation, ctx, context),
            InterpolatedStringExpressionPrimaryNode interpStr => BindInterpolatedString(interpStr, ctx, context),
            ThisExpressionPrimaryNode thisExpr => BindThis(thisExpr, ctx, context),
            ObjectCreationExpressionPrimaryNode objectCreation => BindObjectCreation(objectCreation, ctx, context),
            ObjectCreationExpressionNoArgsPrimaryNode noArgs => BindObjectCreationNoArgs(noArgs, ctx, context),
            TargetTypedNewExpressionPrimaryNode targetTypedNew => BindTargetTypedNew(
                targetTypedNew, targetTypedNew.Arguments, targetTypedNew.Initializer, ctx, context),
            TargetTypedNewExpressionNoArgsPrimaryNode initializerOnly => BindTargetTypedNew(
                initializerOnly, null, initializerOnly.Initializer, ctx, context),
            FieldKeywordExpressionPrimaryNode fieldKeyword => BindFieldKeyword(fieldKeyword, ctx, context),
            DefaultExpressionPrimaryNode named => BindDefault(named, ctx, context),
            DefaultLiteralExpressionPrimaryNode bare => BindBareDefault(bare, ctx, context),

            TypeLiteralExpressionPrimaryNode typeLiteral => BindTypeLiteral(typeLiteral, ctx, context),
            RegexLiteralExpressionPrimaryNode regexLiteral => LiteralBinder.BindRegexLiteral(
                regexLiteral, context),

            _ => new UnresolvedExpression(node),
        };
    }

    /// <summary>
    /// Binds a type spelled in value position. For <c>void</c> the target type decides among
    /// three readings -- the unit value where a void is expected, absence where an optional
    /// is, and the type literal everywhere else -- so one token never needs three spellings.
    /// </summary>
    private static Expression BindTypeLiteral(
        TypeLiteralExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var referenced = context.Resolver.Resolve(node.TypeRef, ctx.Scope);

        if(referenced is ErrorType)
        {
            return new ErrorExpression(node);
        }

        if(OptionalUnion.IsVoid(referenced) && ctx.TargetType is { } target)
        {
            if(ResultTypes.Of(target) is { } result
                && (OptionalUnion.IsVoid(result.Success) || OptionalUnion.ContainsVoid(result.Success)
                    || OptionalUnion.IsVoid(result.Error) || OptionalUnion.ContainsVoid(result.Error)))
            {
                return new VoidLiteralExpression(node, VoidReading.Singleton, referenced);
            }

            if(OptionalUnion.IsVoid(target))
            {
                return new VoidLiteralExpression(node, VoidReading.Singleton, target);
            }

            if(OptionalUnion.ContainsVoid(target))
            {
                return new VoidLiteralExpression(node, VoidReading.Absence, target);
            }
        }

        return TypeNameValues.Literal(node, referenced, ctx.Scope, context);
    }

    private static Expression BindDefault(DefaultExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var type = context.Resolver.Resolve(node.Type, ctx.Scope, values);

        return RefinementClosings.Refuse(type, null, node, context.Diagnostics)
            ? new ErrorExpression(node)
            : new DefaultExpression(node, type) { Captures = values.Captures };
    }

    private static Expression BindBareDefault(
        DefaultLiteralExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        if(ctx.TargetTypeIsFailed)
        {
            return new ErrorExpression(node);
        }

        if(ctx.TargetType is not { } target || target is ErrorType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DefaultNeedsTargetType, node, null);
            return new ErrorExpression(node);
        }

        return RefinementClosings.Refuse(target, null, node, context.Diagnostics)
            ? new ErrorExpression(node)
            : new DefaultExpression(node, target) { IsTargetTyped = true };
    }

    private static Expression BindFieldKeyword(FieldKeywordExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        if(ctx.EnclosingProperty is not { } property)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.FieldKeywordOutsideAccessor, node, null);
            return new ErrorExpression(node);
        }

        property.UsesBackingField = true;
        return new BackingFieldReferenceExpression(node, property);
    }

    /// <summary>
    /// The grammar admits <c>this</c> in any expression position, so both invalid placements are
    /// rejected here rather than left for the C# backend -- but neither is checked for: the receiver is
    /// RESOLVED like any other name, and a static member and a chain with no type in it are the two ways
    /// that resolution fails. A type scope answers with its definition, which a value never has as its
    /// type, so <see cref="SelfConstruction"/> stands in; a receiver the scope already typed, as a clone
    /// body's is, is kept.
    /// </summary>
    private static Expression BindThis(ThisExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        switch(ctx.Scope.Lookup(LookupRequest.Receiver(node)))
        {
            case ReceiverResult { Type: MemberType definition }:
                return new ThisExpression(node, SelfConstruction.Of(definition, context.ProgramModel.TypeInterner)) { DeclaredTier = ctx.EnclosingMethod?.DeclaredThisTier };

            case ReceiverResult receiver:
                return new ThisExpression(node, receiver.Type) { DeclaredTier = ctx.EnclosingMethod?.DeclaredThisTier };

            case StaticReceiverResult:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ThisInStaticMember, node, null);
                return new ErrorExpression(node);

            default:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ThisOutsideType, node, null);
                return new ErrorExpression(node);
        }
    }

    private static Expression BindObjectCreation(ObjectCreationExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return BindNamedCreation(node, node.Type, node.TypeArgs, node.Arguments, node.Initializer, ctx, context);
    }

    /// <summary>
    /// Binds <c>new T { ... }</c>, whose omitted argument list is a separate grammar alternative
    /// rather than an empty one, so the two forms cannot share a node type.
    /// </summary>
    private static Expression BindObjectCreationNoArgs(
        ObjectCreationExpressionNoArgsPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return BindNamedCreation(node, node.Type, node.TypeArgs, null, node.Initializer, ctx, context);
    }

    private static Expression BindNamedCreation(
        Storm.Runtime.SyntaxNode node,
        QualifiedIdentifierNode typeNode,
        TypeArgumentListNode? typeArgList,
        ArgumentListNode? argumentList,
        PropertyInitializerBlockNode? initializer,
        BindingContext ctx,
        BuilderContext context)
    {
        IMistType type;
        var values = new SlotValueBinder(ctx, context);
        if(typeArgList is not null)
        {
            var typeName = QualifiedNameHelper.Build(typeNode);
            var definition = context.Resolver.WithValues(values,
                () => context.Resolver.ResolveGenericDefinition(typeName, typeArgList, ctx.Scope, node));
            if(definition is ErrorType)
            {
                return new ErrorExpression(node);
            }

            var typeArgs = context.Resolver.BindPack(
                definition, context.Resolver.ResolveTypeArguments(typeArgList, ctx.Scope, definition, values), node);

            if(definition is TypeAlias alias)
            {
                type = context.Resolver.ExpandAlias(alias, typeArgs, node, ctx.Scope);
            }
            else
            {
                var enclosing = context.Resolver.EnclosingConstruction(definition, ctx.Scope);
                context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, typeArgs, node, enclosing, ctx.Scope);
                type = context.Resolver.Construct(definition, typeArgs, ctx.Scope, enclosing);
            }
        }
        else
        {
            var resolved = context.Resolver.ResolveNamed(typeNode, typeArguments: null, ctx.Scope, node);
            type = PackPosition.AsSingleType(resolved, ctx.Scope, node, context.Diagnostics);
        }

        if((type as ConstructedType)?.Definition is AbstractType || type is AbstractType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AbstractConstructed, node, null, DiagnosticSnapshot.Type(type));
            return new ErrorExpression(node);
        }

        if(RefinementClosings.RefuseCreation(type, node, context.Diagnostics))
        {
            return new ErrorExpression(node);
        }

        return BindConstruction(node, type, argumentList, initializer, ctx, context, values.Captures);
    }

    private static Expression BindTargetTypedNew(
        Storm.Runtime.SyntaxNode node,
        ArgumentListNode? arguments,
        PropertyInitializerBlockNode? initializer,
        BindingContext ctx,
        BuilderContext context)
    {
        if(ctx.TargetTypeIsFailed)
        {
            return new ErrorExpression(node, [BindConstruction(node, ctx.TargetType ?? ErrorType.Instance, arguments, initializer, ctx, context)]);
        }

        if(ctx.TargetType is not { } target || target is ErrorType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TargetTypedNewNeedsTargetType, node, null);
            return new ErrorExpression(node);
        }

        if(target is TypeParameter parameter)
        {
            var creation = BindConstruction(node, parameter, arguments, initializer, ctx, context);
            return creation is NewExpression built && !ConstructorConstraintSelection.Promises(parameter, built.Arguments, built.WrittenRef)
                ? RefuseTarget(target, node, context, built)
                : creation;
        }

        if(Definition(target) is not ConcreteType)
        {
            return RefuseTarget(target, node, context);
        }

        if(RefinementClosings.RefuseCreation(target, node, context.Diagnostics))
        {
            return new ErrorExpression(node);
        }

        return BindConstruction(node, target, arguments, initializer, ctx, context);
    }

    private static ErrorExpression RefuseTarget(
        IMistType target, Storm.Runtime.SyntaxNode node, BuilderContext context, NewExpression? built = null)
    {
        if(built is null || !built.Arguments.Any(PriorFailure.Of))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TargetTypeNotConstructible, node, null, DiagnosticSnapshot.Type(target, MistType.StripArity(target.Name)));
        }

        return new ErrorExpression(node, built is null ? [] : [built]);
    }

    private static Expression BindConstruction(
        Storm.Runtime.SyntaxNode node,
        IMistType type,
        ArgumentListNode? argumentList,
        PropertyInitializerBlockNode? initializer,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<SlotCapture>? captures = null)
    {
        var ((settled, writtenRef, emptySpreads), choice) = BindConstructorCall(
            type, argumentList, node, ctx, context, ReceiverAccess.Creatable(ConstructorsOf(type), ctx.Scope));

        if(initializer is null && settled is [var only] && LiteralBinder.AsRegexLiteral(only, type) is { } pattern)
        {
            return pattern;
        }

        var interner = context.ProgramModel.TypeInterner;
        var parameterTypes = choice.Selected?.ParametersList.ConvertAll(
            parameter => choice.Substitution.Apply(parameter.Type, interner));

        var constructor = type is TypeParameter ? null : choice.Selected;

        var creation = new NewExpression(
            node,
            type,
            OwnedProvenance.AtParameters(
                context.ProgramModel.Clones,
                ImplicitConversions.AtParameters(settled, choice.Selected, parameterTypes, interner, (ctx.Scope, context)), constructor?.ParametersList),
            constructor,
            ObjectInitializerBinder.Bind(initializer, type, ctx, context),
            parameterTypes)
        {
            ContextTypes = ContextBinding.TypesOf(constructor, contextType => choice.Substitution.Apply(contextType, interner)),
            Captures = captures ?? [],
            WrittenRef = writtenRef,
            EmptySpreads = emptySpreads,
            IsLeftToCSharp = choice.IsLeftToCSharp,
        };

        return choice.FailureExpression is { } failure
            ? new ErrorExpression(node, [creation], failure.DeferredDiagnostic)
            : creation;
    }

    private static IMistType Definition(IMistType type)
    {
        return (type as ConstructedType)?.Definition ?? type;
    }

    /// <summary>
    /// The type whose constructors a construction selects from: a newtype declares none of its
    /// own, so construction reaches through to its source's -- the emitted wrapper carries the
    /// source's constructors under the newtype's name. The expression's type stays the newtype.
    /// </summary>
    private static IMistType ConstructionTarget(IMistType type)
    {
        var definition = Definition(type);

        if(definition is Newtype { SourceType: { } newtypeSource })
        {
            return Definition(newtypeSource);
        }

        return definition;
    }

    internal static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) BindConstructorCall(
        IMistType type,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<Constructor>? candidates = null)
    {
        if(type is TypeParameter parameter)
        {
            return TypeParameterConstruction.Bind(parameter, argumentList, node, ctx, context);
        }

        candidates ??= ConstructorsOf(type);

        var bound = ArgumentBinder.Bind(
            argumentList, candidates, ctx, context, type as ConstructedType);

        (var arguments, var choice) = SelectConstructor(type, candidates, bound.Arguments, bound.WrittenRef, argumentList, node, ctx, context);

        var settled = choice.FailureExpression is not null
            ? arguments
            : ArgumentBinder.Settle(arguments, choice.Selected?.ParametersList, choice.Substitution, ctx, context);

        return (bound with { Arguments = settled }, choice);
    }

    internal static List<Constructor> ConstructorsOf(IMistType type)
    {
        return ConstructionTarget(type) is ConcreteType concrete
            ? concrete.ConstructorsList.FindAll(candidate => !candidate.Modifiers.IsStatic)
            : [];
    }

    /// <summary>
    /// Selects nothing, and reports nothing, for a type that is not concrete: a type parameter goes to
    /// <see cref="TypeParameterConstruction"/>, and any other such construction is reported elsewhere.
    /// </summary>
    private static (IReadOnlyList<Expression> Arguments, OverloadChoice<Constructor> Choice) SelectConstructor(
        IMistType type,
        IReadOnlyList<Constructor> declared,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool> argumentIsRef,
        ArgumentListNode? written,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        var constructed = type as ConstructedType;

        if(ConstructionTarget(type) is not ConcreteType definition)
        {
            return (arguments, new OverloadChoice<Constructor> { Selected = null });
        }

        if(declared.Count == 0)
        {
            return (arguments, UnmatchedAtRuntime(type, definition, arguments, argumentIsRef, written, node, ctx, context)
                ?? ImplicitConstruction(definition, arguments, node, context, Definition(type)));
        }

        (arguments, var choice) = ChooseConstructor(declared, arguments, argumentIsRef, constructed, written, ctx, context);

        if(choice.Selected is null)
        {
            var name = MistType.StripArity(definition.Name);

            choice.FailureExpression = OverloadFailure.Retain(
                choice, declared, arguments,
                $"constructor '{name}'", node, context.Diagnostics);
        }

        return (arguments, choice);
    }

    private static (IReadOnlyList<Expression> Arguments, OverloadChoice<Constructor> Choice) ChooseConstructor(
        IReadOnlyList<Constructor> candidates,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool> argumentIsRef,
        ConstructedType? constructed,
        ArgumentListNode? written,
        BindingContext ctx,
        BuilderContext context,
        bool judgesLone = false)
    {
        return FlagsBinder.Choose(arguments, written, ctx, context, tried => OverloadResolution.Select(
            candidates, tried, constructed, null, context.ProgramModel.TypeInterner,
            argumentIsRef, lambdas: new LambdaTrials(ctx, context), contextual: new ContextualExpressionTrials(ctx, context),
            constructTask: context.Resolver.ConstructTask, judgesLone: judgesLone));
    }

    private static OverloadChoice<Constructor>? UnmatchedAtRuntime(
        IMistType type,
        ConcreteType definition,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool> argumentIsRef,
        ArgumentListNode? written,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        if(arguments.Count == 0 || Definition(type) is Newtype || definition.RuntimeConstructors?.Value is not { Count: > 0 } runtime)
        {
            return null;
        }

        var (_, choice) = ChooseConstructor(runtime, arguments, argumentIsRef, type as ConstructedType, written, ctx, context, judgesLone: true);

        if((!choice.NoArityMatch && choice.Unresolvable.Count == 0) || choice.Unresolvable.Any(candidate => IsUnjudged(candidate, arguments)))
        {
            return null;
        }

        choice.FailureExpression = OverloadFailure.Retain(
            choice, runtime, arguments,
            $"constructor '{MistType.StripArity(definition.Name)}'", node, context.Diagnostics);

        return choice;
    }

    /// <summary>
    /// Whether C# converts an argument in a way the model does not: text, an array or a span to a span of its element,
    /// and a function over <c>unknown</c> to a delegate over <c>object</c>.
    /// </summary>
    private static bool IsUnjudged(Constructor candidate, IReadOnlyList<Expression> arguments)
    {
        return candidate.ParametersList.Zip(arguments).Any(pair => pair.First.Type switch
        {
            FunctionType function => function.ParameterTypes.Any(taken => taken.FullyQualifiedName == "System.Object"),
            ConstructedType { Definition: var definition, TypeArguments: [var element, ..] } => RunTimeClosings.IsSpan(definition)
                && SpannedElement(ConversionClassifier.Normalized(ConversionRelation.Unrefined(pair.Second.Type), interner: null)) == element.FullyQualifiedName,
            _ => false,
        });
    }

    private static string? SpannedElement(IMistType type)
    {
        if(type.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName)
        {
            return WellKnownTypes.Char.FullyQualifiedName;
        }

        var element = type is ConstructedType { Definition: var definition, TypeArguments: [var spanned, ..] } && RunTimeClosings.IsSpan(definition)
            ? spanned
            : Indexability.ArrayElement(type);

        return element?.FullyQualifiedName;
    }

    /// <summary>
    /// The selection on a type declaring no instance constructor: its implicit parameterless one
    /// (defaultability Requirement 4.1), left unnamed so the emitter writes a bare construction, and
    /// refused any argument. Only a source declaration is known to declare none -- an Ambient or
    /// intrinsic type's list can omit constructors its projection has, and a clone takes its source's. A scalar's
    /// projection has none, but the wrapper of a newtype over one takes the value.
    /// </summary>
    private static OverloadChoice<Constructor> ImplicitConstruction(
        ConcreteType definition, IReadOnlyList<Expression> arguments, Storm.Runtime.SyntaxNode node, BuilderContext context, IMistType written)
    {
        var declaresNone = definition is { IsIntrinsic: false, CloneSource: null, Assembly.Kind: not MistAssemblyKind.Ambient }
            || (definition.IsIntrinsic && Scalars.Contains(written.FullyQualifiedName));
        var lacksParameterless = LacksParameterlessConstructor(definition);
        var choice = new OverloadChoice<Constructor> { Selected = null, NoArityMatch = arguments.Count > 0 ? declaresNone : lacksParameterless };

        if(choice.NoArityMatch)
        {
            var implicitConstructor = new Constructor(definition.Name, definition, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = definition,
            };

            choice.FailureExpression = OverloadFailure.Retain(
                choice, lacksParameterless ? [] : [implicitConstructor], arguments,
                $"constructor '{MistType.StripArity(definition.Name)}'", node, context.Diagnostics);
        }

        return choice;
    }

    /// <summary>
    /// Standard declares the constructors an intrinsic class has, except that <c>ValueTask</c>, a Mist class over a
    /// CLR struct, keeps the struct's own parameterless one. Asked only of a type that declares none.
    /// </summary>
    private static bool LacksParameterlessConstructor(ConcreteType definition)
    {
        return definition is ClassType { IsIntrinsic: true } && definition.FullyQualifiedName != WellKnownTypes.ValueTaskGeneric.FullyQualifiedName;
    }

    private static Expression BindArrayCreation(ArrayCreationExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var element = context.Resolver.ResolveWithFailure(values, () => ResolveElementType(node.Type, ctx, context));
        var size = SizeOf(node.Size, ctx, context);
        var (length, captures) = LengthOf(size, node.Size, WellKnownTypes.Array, context);
        var arrayType = context.Resolver.ConstructLengthIndexed(WellKnownTypes.Array, element.Type, length);
        return new ArrayCreationExpression(node, element.Type, size, arrayType)
        {
            ElementTypeIsFailed = element.IsFailed,
            Captures = [.. values.Captures, .. captures],
        };
    }

    private static (IMistType? Length, IReadOnlyList<SlotCapture> Captures) LengthOf(Expression size, ExpressionNode written, WellKnownType definition, BuilderContext context)
    {
        if(WrittenLength(size) is { } stated)
        {
            return (context.Resolver.LiftInt(stated), []);
        }

        return SlotValueBinder.CaptureLength(size, written, definition, context) is { } capture ? (capture.Value, [capture]) : (null, []);
    }

    private static int? WrittenLength(Expression size)
    {
        return size is LiteralExpression literal && IntegralConstant.Of(literal.Value) is { } written && written >= 0 && written <= int.MaxValue
            ? (int)written
            : null;
    }

    private static Expression SizeOf(ExpressionNode node, BindingContext ctx, BuilderContext context)
    {
        return ImplicitConversions.DeclaredAt(BindExpression(node, ctx, context), context.Resolver.LookupWellKnown(WellKnownTypes.Int32), context.ProgramModel.TypeInterner, (ctx.Scope, context));
    }

    /// <summary>
    /// One syntax produces two types, and only the POSITION tells them apart: `stackalloc T[n]` says
    /// nothing about mutability, so a readonly-span binding is what makes the result a readonly span.
    /// Anything else -- including no target at all -- takes the mutable one, which converts to the
    /// readonly span anyway and so is the answer that closes off least.
    /// </summary>
    private static Expression BindStackalloc(
        StackallocExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var elementType = context.Resolver.WithValues(values, () => ResolveElementType(node.Type, ctx, context));
        var size = SizeOf(node.Size, ctx, context);

        // Read off the DEFINITION rather than the target's own name, which carries its arguments and so
        // never equals the bare declaration's.
        var definition = ctx.TargetType is ConstructedType constructed
            && constructed.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName
                ? WellKnownTypes.ReadOnlySpan
                : WellKnownTypes.Span
                ;

        var (length, captures) = LengthOf(size, node.Size, definition, context);

        return new StackallocExpression(
            node, elementType, size, context.Resolver.ConstructLengthIndexed(definition, elementType, length))
        { Captures = [.. values.Captures, .. captures] };
    }

    private static IMistType ResolveElementType(ElementTypeRefNode elementTypeRef, BindingContext ctx, BuilderContext context)
    {
        var resolved = elementTypeRef switch
        {
            PrimitiveElementTypeRefElementTypeRefNode primitiveRef => context.Resolver.ResolveReservedAlias(primitiveRef.PrimitiveType),
            UnknownElementTypeRefElementTypeRefNode => UnknownType.Instance,
            NamedElementTypeRefElementTypeRefNode namedRef => PackPosition.AsSingleType(
                context.Resolver.ResolveNamed(namedRef.Name, namedRef.TypeArgs, ctx.Scope, namedRef), ctx.Scope, namedRef, context.Diagnostics),
            FuncElementTypeRefElementTypeRefNode funcRef => context.Resolver.ResolveFunction(
                funcRef.TypeArgs, ctx.Scope, funcRef),
            ResultlessFuncElementTypeRefElementTypeRefNode resultless => context.Resolver.ResolveResultlessFunction(
                resultless.ResultlessFunctionType, ctx.Scope),
            TupleElementTypeRefElementTypeRefNode tupleRef => context.Resolver.Resolve(tupleRef.Tuple, ctx.Scope),
            UnionElementTypeRefElementTypeRefNode unionRef => context.Resolver.Resolve(unionRef.Union, ctx.Scope),
            _ => ErrorType.Instance,
        };

        return elementTypeRef is NamedElementTypeRefElementTypeRefNode { Pure: not null } or FuncElementTypeRefElementTypeRefNode { Pure: not null }
            or PrimitiveElementTypeRefElementTypeRefNode { Pure: not null }
            ? PureFunctionReference.Apply(resolved, elementTypeRef, context)
            : resolved;
    }

    private static Expression BindInterpolatedString(InterpolatedStringExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var parts = new List<InterpolatedStringPart>();

        foreach(var part in node.InterpolatedString.Parts)
        {
            switch(part)
            {
                case TextPartInterpolatedPartNode textPart:
                    parts.Add(new InterpolatedStringText(textPart.Text.Lexeme));
                    break;

                case ExpressionPartInterpolatedPartNode exprPart:
                    var expr = BindExpression(exprPart.Expression, ctx, context);
                    parts.Add(new InterpolatedStringHole(expr));
                    break;
            }
        }

        var type = context.Resolver.LookupWellKnown(WellKnownTypes.String);
        return new InterpolatedStringExpression(node, parts, type);
    }
}