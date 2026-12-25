using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class UnaryExpression(
    SyntaxNode node,
    UnaryOperatorKind operatorKind,
    Expression operand,
    IMistType type) : Expression(node)
{
    public UnaryOperatorKind OperatorKind { get; } = operatorKind;

    public Expression Operand { get; } = operand;

    public Operator? Operator { get; init; }

    public TypeSubstitution OperatorClosing { get; init; } = TypeSubstitution.Empty;

    public IReadOnlyList<IMistType>? ParameterTypes { get; init; }

    public IReadOnlyList<ClosedOperator> AmbiguousOperators { get; init; } = [];

    public override IMistType Type { get; } = type;
}

internal enum UnaryOperatorKind
{
    Negate,
    LogicalNot,
    FromEnd,
    BitwiseNot,
}