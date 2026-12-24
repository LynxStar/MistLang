using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    internal static Expression BindVoidCoalescing(VoidCoalescingNode node, BindingContext ctx, BuilderContext context)
    {
        return BindVoidCoalescing(node, ctx, context, out _);
    }

    internal static Expression BindVoidCoalescing(
        VoidCoalescingNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        var left = BindLogicalOr(node.Left, ctx, context, out rejectedTypeArguments);

        if(rejectedTypeArguments || IsBare(node.LogicalOrs))
        {
            return left;
        }

        // Each link un-lifts: the right operand binds against the non-void portion of its left, since it
        // supplies a value exactly when the left holds absence -- and the link IS that portion unless the
        // right operand is itself still optional, in which case the absence survives to the next link.
        foreach(var operand in node.LogicalOrs)
        {
            var interner = context.ProgramModel.TypeInterner;
            var portion = OptionalLifting.NonVoidPortion(left.Type, interner);
            var portionFailed = PriorFailure.InTypeSlot(portion, left);

            Expression right;
            using(ctx.PushTargetType(portion, portionFailed))
            using(ctx.PushOperand(!FlagsBinder.IsLiteral(AssignmentTargets.BarePostfix(operand))))
            {
                right = BindLogicalOr(operand, ctx, context, out rejectedTypeArguments);
                if(rejectedTypeArguments)
                {
                    return right;
                }

                right = ImplicitConversions.At(right, portion, interner, (ctx.Scope, context));
            }

            var resultType = OptionalUnion.ContainsVoid(right.Type)
                ? OptionalLifting.Lift(portion, context.Resolver.LookupWellKnown(WellKnownTypes.Void), interner)
                : portion;

            left = new CoalesceExpression(node, left, right, resultType);
        }

        return left;
    }

    private static Expression BindLogicalOr(
        LogicalOrNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        var left = BindLogicalAnd(node.Left, ctx, context, out rejectedTypeArguments);

        if(rejectedTypeArguments || IsBare(node.LogicalAnds))
        {
            return left;
        }

        foreach(var operand in node.LogicalAnds)
        {
            var right = BindLogicalAnd(operand, ctx, context, out rejectedTypeArguments);
            if(rejectedTypeArguments)
            {
                return right;
            }

            left = MakeBinary(node, left, BinaryOperatorKind.LogicalOr, right, ctx, context);
        }

        return left;
    }

    private static Expression BindLogicalAnd(
        LogicalAndNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        var left = BindEquality(node.Left, ctx, context, out rejectedTypeArguments);

        if(rejectedTypeArguments || IsBare(node.Equalitys))
        {
            return left;
        }

        foreach(var operand in node.Equalitys)
        {
            var right = BindEquality(operand, ctx, context, out rejectedTypeArguments);
            if(rejectedTypeArguments)
            {
                return right;
            }

            left = MakeBinary(node, left, BinaryOperatorKind.LogicalAnd, right, ctx, context);
        }

        return left;
    }

    private static Expression BindEquality(
        EqualityNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        var compared = node.Group0 is [var beside, ..] && IsLiteral(node.Left) ? FlagsBinder.Compared(beside.Right, ctx, context) : null;
        var left = BindCompared(node.Left, compared, ctx, context, out rejectedTypeArguments);
        if(rejectedTypeArguments)
        {
            return left;
        }

        foreach(var group in node.Group0)
        {
            var op = MapOperator(group.Operator.Lexeme);
            compared = IsLiteral(group.Right) ? FlagsBinder.Compared(left, context) : null;
            var right = BindCompared(group.Right, compared, ctx, context, out rejectedTypeArguments);
            if(rejectedTypeArguments)
            {
                return right;
            }

            left = MakeBinary(node, left, op, right, ctx, context);
        }

        return left;
    }

    private static bool IsLiteral(RelationalNode operand)
    {
        return FlagsBinder.IsLiteral(AssignmentTargets.BarePostfix(operand));
    }

    private static Expression BindCompared(
        RelationalNode operand, EnumType? flags, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        if(flags is null)
        {
            return BindRelational(operand, ctx, context, out rejectedTypeArguments);
        }

        using(ctx.PushTargetType(flags))
        {
            return BindRelational(operand, ctx, context, out rejectedTypeArguments);
        }
    }

    internal static Expression BindRelational(
        RelationalNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        rejectedTypeArguments = false;
        switch(node)
        {
            case IsExpressionRelationalNode isExpression:
                return BindIs(isExpression, ctx, context);

            case AsExpressionRelationalNode asExpression:
                return BindAs(asExpression, ctx, context);

            case RelationalComparisonRelationalNode comparison:
                {
                    var left = BindComparisonOperand(comparison.Left, ctx, context, out rejectedTypeArguments);
                    if(rejectedTypeArguments)
                    {
                        return left;
                    }

                    foreach(var group in comparison.Group0)
                    {
                        var op = MapOperator(group.Operator.Lexeme);
                        var right = BindComparisonOperand(group.Right, ctx, context, out rejectedTypeArguments);
                        if(rejectedTypeArguments)
                        {
                            return right;
                        }

                        left = MakeBinary(node, left, op, right, ctx, context);
                    }

                    return left;
                }

            default:
                return new UnresolvedExpression(node);
        }
    }

    private static Expression BindComparisonOperand(
        BitwiseOrNode operand, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        rejectedTypeArguments = false;
        if(operand.Origin is not ParsedOrigin { AmbiguousTypeArgumentSpans.IsEmpty: false } parsed)
        {
            return BindBitwiseOr(operand, ctx, context);
        }

        Expression bound = null!;
        var reports = context.Diagnostics.Withhold(() => bound = BindBitwiseOr(operand, ctx, context));
        if(reports.Occurrences is not [{ Descriptor: var descriptor, Location: SourceRange location }]
            || location.Offset + location.Length != operand.Span.End
            || (descriptor != ProgramModelDiagnostics.MethodGroupNotConverted && descriptor != ProgramModelDiagnostics.UnresolvedIdentifier))
        {
            reports.Commit();
            return bound;
        }

        reports.Discard();
        foreach(var span in parsed.AmbiguousTypeArgumentSpans)
        {
            context.Diagnostics.ReportTyped(ParserDiagnostics.ParseError, new SourceRange(new SourceIdentity(parsed.Source), span.Start, span.Length),
                new TextValue(ParserDiagnostics.NameDependentArgument));
        }

        rejectedTypeArguments = true;
        return new ErrorExpression(operand);
    }
}