using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ExpressionBinder
{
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
            ArrayCreationExpressionPrimaryNode arrayCreation => (Expression)AllocationBinding.BindArray(arrayCreation, new AllocationSite(ctx, context)),
            StackallocExpressionPrimaryNode allocation => (Expression)AllocationBinding.BindStack(allocation, new AllocationSite(ctx, context)),
            InterpolatedStringExpressionPrimaryNode interpStr => BindInterpolatedString(interpStr, ctx, context),
            ThisExpressionPrimaryNode thisExpr => BindThis(thisExpr, ctx, context),
            PrimitiveObjectCreationExpressionPrimaryNode primitiveCreation => BindConstruction(primitiveCreation,
                context.Resolver.ResolveReservedAlias(primitiveCreation.Type), primitiveCreation.Arguments, primitiveCreation.Initializer, ctx, context),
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

    private static Expression BindTypeLiteral(
        TypeLiteralExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return TypeNameValues.Bind(node, ctx, context);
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
                return new ThisExpression(node, SelfConstruction.In(ctx.Scope, definition, context.ProgramModel.TypeInterner)) { DeclaredTier = ctx.EnclosingMethod?.DeclaredThisTier };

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
        return (Expression)ObjectCreationBinding.Named(node.Type, node.TypeArgs, node.Nested,
            new ObjectCreationSite(node, node.Arguments, node.Initializer, ctx, context, values: new SlotValueBinder(ctx, context)));
    }

    private static Expression BindObjectCreationNoArgs(ObjectCreationExpressionNoArgsPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ObjectCreationBinding.Named(node.Type, node.TypeArgs, node.Nested,
            new ObjectCreationSite(node, null, node.Initializer, ctx, context, values: new SlotValueBinder(ctx, context)));
    }

    private static Expression BindTargetTypedNew(
        Storm.Runtime.SyntaxNode node, ArgumentListNode? arguments, PropertyInitializerBlockNode? initializer, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ObjectCreationBinding.Contextual(new ObjectCreationSite(node, arguments, initializer, ctx, context));
    }

    private static Expression BindConstruction(
        Storm.Runtime.SyntaxNode node, IMistType type, ArgumentListNode? arguments, PropertyInitializerBlockNode? initializer, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ObjectCreationBinding.Construct(type, new ObjectCreationSite(node, arguments, initializer, ctx, context));
    }

    internal static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) BindConstructorCall(
        IMistType type,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<Constructor>? candidates = null)
    {
        var site = new ObjectCreationSite(node, argumentList, null, ctx, context, candidates);
        ObjectCreationBinding.Call(type, site);
        return site.Result;
    }

    internal static List<Constructor> ConstructorsOf(IMistType type)
    {
        var definition = ObjectCreationBinding.Definition(type);
        return ObjectCreationBinding.Target(definition, definition is Newtype { SourceRejected: true }) is ConcreteType concrete
            ? concrete.ConstructorsList.FindAll(ObjectCreationBinding.Instance)
            : [];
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