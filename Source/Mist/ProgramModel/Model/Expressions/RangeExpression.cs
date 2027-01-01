using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// <c>a..b</c>, and the three forms that omit a bound. A bound is null where source omitted it, never
/// a substituted zero or length.
/// </summary>
internal sealed class RangeExpression(
    SyntaxNode node,
    Expression? start,
    Expression? end,
    IMistType type) : Expression(node)
{
    public override SequenceOperation.Bounds Sequence { get; } = new(start, end);

    public Expression? Start { get; } = start;

    public Expression? End { get; } = end;

    public override IMistType Type { get; } = type;
}