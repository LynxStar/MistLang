using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class SwapExpression(SyntaxNode node, Expression left, Expression right, IMistType type) : Expression(node)
{
    public Expression Left { get; } = left;

    public Expression Right { get; } = right;

    public override IMistType Type { get; } = type;
}