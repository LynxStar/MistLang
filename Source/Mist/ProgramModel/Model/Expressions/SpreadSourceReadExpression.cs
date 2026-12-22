using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class SpreadSourceReadExpression(SyntaxNode node, SpreadSourceExpression source) : Expression(node)
{
    public SpreadSourceExpression Source { get; } = source;

    public override IMistType Type => Source.Type;
}