using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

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
        var result = ComparisonBinding.Coalesce(node, new ComparisonSteps(ctx, context));
        rejectedTypeArguments = result.RejectedTypeArguments;
        return (Expression)result.Value;
    }

    internal static Expression BindRelational(
        RelationalNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        var result = ComparisonBinding.Relational(node, new ComparisonSteps(ctx, context));
        rejectedTypeArguments = result.RejectedTypeArguments;
        return (Expression)result.Value;
    }

    private sealed class ComparisonSteps(BindingContext ctx, BuilderContext context) : IComparisonSteps
    {
        public IFailureValue BindBitwise(BitwiseOrNode node)
        {
            return BindBitwiseOr(node, ctx, context);
        }

        public IFailureValue BindIs(IsExpressionRelationalNode node)
        {
            return OperatorBinder.BindIs(node, ctx, context);
        }

        public IFailureValue BindAs(AsExpressionRelationalNode node)
        {
            return OperatorBinder.BindAs(node, ctx, context);
        }

        public IFailureValue Unresolved(RelationalNode node)
        {
            return new UnresolvedExpression(node);
        }

        public BinaryOperatorKind Operator(string? lexeme)
        {
            return MapOperator(lexeme);
        }

        public IFailureValue Binary(SyntaxNode node, IFailureValue left, BinaryOperatorKind kind, IFailureValue right)
        {
            return MakeBinary(node, (Expression)left, kind, (Expression)right, ctx, context);
        }

        public bool IsComparedLiteral(RelationalNode node)
        {
            return FlagsBinder.IsLiteral(AssignmentTargets.BarePostfix(node));
        }

        public IEnumType? ProbeNeighbor(RelationalNode node)
        {
            return FlagsBinder.Compared(node, ctx, context);
        }

        public IEnumType? ComparedFlags(IFailureValue value)
        {
            return FlagsBinder.Compared((Expression)value, context);
        }

        public ComparisonOperand InComparisonTarget(RelationalNode node, IEnumType target)
        {
            using var frame = ctx.PushTargetType(target);
            return ComparisonBinding.Relational(node, this);
        }

        public IMistType NonVoidPortion(IFailureValue value)
        {
            return OptionalLifting.NonVoidPortion(value.Type, context.ProgramModel.TypeInterner);
        }

        public bool PortionFailed(IMistType portion, IFailureValue value)
        {
            return PriorFailure.InTypeSlot(portion, (Expression)value);
        }

        public ComparisonOperand InCoalescingTarget(LogicalOrNode node, IMistType target, bool failed)
        {
            using var frame = ctx.PushTargetType(target, failed);
            return ComparisonBinding.CoalescingTarget(node, target, this);
        }

        public bool IsCoalescingLiteral(LogicalOrNode node)
        {
            return FlagsBinder.IsLiteral(AssignmentTargets.BarePostfix(node));
        }

        public ComparisonOperand InCoalescingOperand(LogicalOrNode node, IMistType target, bool isOperand)
        {
            using var frame = ctx.PushOperand(isOperand);
            return ComparisonBinding.CoalescingRight(node, target, this);
        }

        public IFailureValue Convert(IFailureValue value, IMistType target)
        {
            return ImplicitConversions.At((Expression)value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        }

        public bool ContainsVoid(IMistType type)
        {
            return OptionalUnion.ContainsVoid(type);
        }

        public IMistType Lift(IMistType portion)
        {
            return OptionalLifting.Lift(portion, context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);
        }

        public IFailureValue Coalesced(VoidCoalescingNode node, IFailureValue left, IFailureValue right, IMistType type)
        {
            return new CoalesceExpression(node, (Expression)left, (Expression)right, type);
        }

        public int AmbiguousArgumentCount(BitwiseOrNode node)
        {
            return node.Origin is ParsedOrigin { AmbiguousTypeArgumentSpans.IsEmpty: false } parsed
                ? parsed.AmbiguousTypeArgumentSpans.Length : 0;
        }

        public IComparisonTrial WithholdBitwise(BitwiseOrNode node)
        {
            return new ComparisonTrial(node, ctx, context);
        }

        public void ReportRejectedArgument(BitwiseOrNode node, int index)
        {
            var parsed = node.Origin as ParsedOrigin ?? throw new InvalidOperationException("A rejected argument requires a parsed origin.");
            var span = parsed.AmbiguousTypeArgumentSpans[index];
            context.Diagnostics.ReportTyped(ParserDiagnostics.ParseError, new SourceRange(new SourceIdentity(parsed.Source), span.Start, span.Length),
                new TextValue(ParserDiagnostics.NameDependentArgument));
        }

        public IFailureValue Rejected(BitwiseOrNode node)
        {
            return new ErrorExpression(node);
        }
    }

    private sealed class ComparisonTrial : IComparisonTrial
    {
        private readonly Withheld reports;

        public ComparisonTrial(BitwiseOrNode node, BindingContext ctx, BuilderContext context)
        {
            Expression bound = null!;
            reports = context.Diagnostics.Withhold(() => bound = BindBitwiseOr(node, ctx, context));
            Value = bound;
        }

        public IFailureValue Value { get; }
        public int Count => reports.Occurrences.Length;

        public int? RangeEnd(int index)
        {
            return reports.Occurrences[index].Location is SourceRange location ? location.Offset + location.Length : null;
        }

        public bool EligibleDescriptor(int index)
        {
            var descriptor = reports.Occurrences[index].Descriptor;
            return descriptor == ProgramModelDiagnostics.MethodGroupNotConverted || descriptor == ProgramModelDiagnostics.UnresolvedIdentifier;
        }

        public void Commit()
        {
            reports.Commit();
        }

        public void Discard()
        {
            reports.Discard();
        }
    }
}