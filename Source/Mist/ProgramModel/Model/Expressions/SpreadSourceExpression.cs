using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// The tuple an expanded spread takes its elements from, evaluated once for all the slots it fills (variadics
/// Requirement 8.2). The first element's access holds this node and so evaluates <see cref="Operand"/>; every
/// later one holds a <see cref="SpreadSourceReadExpression"/> of it.
/// </summary>
internal sealed class SpreadSourceExpression(SyntaxNode node, Expression operand) : Expression(node)
{
    public Expression Operand { get; } = operand;

    public override IMistType Type => Operand.Type;
}