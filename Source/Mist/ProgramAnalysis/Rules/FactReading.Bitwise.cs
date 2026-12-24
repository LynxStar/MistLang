using System.Numerics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactReading
{
    private static Term Bitwise(ref FactState state, BinaryExpression operation, Term left, Term right)
    {
        if(left.Variables.IsEmpty && right.Variables.IsEmpty
            && left.Constant >= (BigInteger)Int128.MinValue && left.Constant <= (BigInteger)Int128.MaxValue
            && right.Constant >= (BigInteger)Int128.MinValue && right.Constant <= (BigInteger)Int128.MaxValue
            && BitwiseOperators.Fold(operation.Type, operation.OperatorKind, (Int128)left.Constant, (Int128)right.Constant) is { } folded)
        {
            return new Term((BigInteger)folded);
        }

        var value = Fresh(ref state, operation.Type, RefinementFindings.Display(operation), operation.Node);
        var first = Bounds(ref state, operation.Left, left);
        var second = Bounds(ref state, operation.Right, right);
        var range = BitwiseRange(operation.OperatorKind, first, second);
        if(range is { } known)
        {
            state = state with { Bag = state.Bag.Add(Fact.In(value, new IntegralSet([known]))) };
        }

        return new Term(value);
    }

    internal static IntegralInterval? BitwiseRange(BinaryOperatorKind kind, IntegralInterval left, IntegralInterval right)
    {
        if(kind == BinaryOperatorKind.BitwiseAnd)
        {
            var first = left.Low >= 0 ? left.High : null;
            var second = right.Low >= 0 ? right.High : null;
            var high = first is { } a && second is { } b ? BigInteger.Min(a, b) : first ?? second;
            return high is { } limit ? new IntegralInterval(0, limit) : null;
        }

        if(kind == BinaryOperatorKind.RightShift && left.Low >= 0 && left.High is { } maximum
            && right.Low is { } count && right.High == count && count >= 0 && count < 64)
        {
            return new IntegralInterval(0, maximum >> (int)count);
        }

        return null;
    }

    private static IntegralInterval Bounds(ref FactState state, Expression expression, Term term)
    {
        if(term.Variables.IsEmpty)
        {
            return new IntegralInterval(term.Constant, term.Constant);
        }

        var value = Fresh(ref state, expression.Type, "bitwise operand", expression.Node);
        state = state with { Bag = state.Bag.Add(new Fact(new Term(value).Subtract(term), Relation.Equal)) };
        var intervals = state.Intervals(value).Intervals;
        return intervals.IsEmpty ? new IntegralInterval(null, null) : new IntegralInterval(intervals[0].Low, intervals[^1].High);
    }
}