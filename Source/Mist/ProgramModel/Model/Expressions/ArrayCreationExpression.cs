using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class ArrayCreationExpression(
    SyntaxNode node,
    IMistType elementType,
    Expression size,
    IMistType type) : Expression(node)
{
    public IMistType ElementType { get; } = elementType;

    public bool ElementTypeIsFailed { get; init; }

    public Expression Size { get; } = size;

    public IReadOnlyList<SlotCapture> Captures { get; init; } = [];

    public override IMistType Type { get; } = type;
}