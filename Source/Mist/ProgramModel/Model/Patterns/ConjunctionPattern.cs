using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

/// <summary>
/// <c>p and q and ...</c>. Matching requires every operand, so operands MAY bind, each keeping its own
/// binding, and the conjunction narrows to the most specific thing any operand proved.
/// </summary>
internal sealed class ConjunctionPattern(
    SyntaxNode node, IMistType narrowedType, IReadOnlyList<Pattern> operands) : Pattern(node)
{
    public IReadOnlyList<Pattern> Operands { get; } = operands;

    public UnionType? UnionInput { get; init; }

    public override IMistType NarrowedType { get; } = narrowedType;

    public override LocalVariable? Binding => null;
}