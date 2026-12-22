using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// The value half of a <see cref="CompoundAssignmentExpression"/> whose operator is
/// <see cref="BinaryOperatorKind.SetFlags"/>: the target's value with <see cref="Flags"/> turned on or off. It
/// means nothing on its own, since the value it changes is the target's.
/// </summary>
internal sealed class FlagChangeExpression(
    SyntaxNode node,
    Expression flags,
    Expression on,
    EnumType flagsType,
    IMistType onType) : Expression(node)
{
    public Expression Flags { get; } = flags;

    public Expression On { get; } = on;

    public EnumType FlagsType { get; } = flagsType;

    public IMistType OnType { get; } = onType;

    public override IMistType Type => FlagsType;
}