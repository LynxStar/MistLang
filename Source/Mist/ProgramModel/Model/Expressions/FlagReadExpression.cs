using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// Not an <see cref="IndexExpression"/>: every rule that reads one of those takes it that an element of storage
/// is reached, and this computes a <c>bool</c> from two numbers.
/// </summary>
internal sealed class FlagReadExpression(
    SyntaxNode node,
    Expression receiver,
    Expression flags,
    EnumType flagsType,
    IMistType type) : Expression(node)
{
    public Expression Receiver { get; } = receiver;

    public Expression Flags { get; } = flags;

    public EnumType FlagsType { get; } = flagsType;

    public override IMistType Type { get; } = type;
}