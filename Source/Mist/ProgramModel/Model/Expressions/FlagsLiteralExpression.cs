using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// Not an <see cref="ArrayLiteralExpression"/> of an unusual type: every rule that reads one of those takes it
/// that storage was created, and this is a number.
/// </summary>
internal sealed class FlagsLiteralExpression(SyntaxNode node, IReadOnlyList<Expression> elements, EnumType type) : Expression(node)
{
    public IReadOnlyList<Expression> Elements { get; } = elements;

    public override EnumType Type { get; } = type;
}