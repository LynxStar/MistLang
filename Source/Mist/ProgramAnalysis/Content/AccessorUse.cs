using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal sealed record AccessorUse(MemberRun? Get, MemberRun? Set, CountedOffset? Offset);

internal sealed record CountedOffset(Property Count, Expression? Distance)
{
    public T Compute<T>(Func<Expression?, T> distance, Func<Property, T> measure, Func<BinaryOperatorKind, T, T, T> combine)
    {
        var offset = distance(Distance);
        var length = measure(Count);
        return combine(BinaryOperatorKind.Subtract, length, offset);
    }
}