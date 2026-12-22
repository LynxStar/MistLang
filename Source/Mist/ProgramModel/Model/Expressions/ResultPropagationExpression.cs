using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class ResultPropagationExpression(
    SyntaxNode node, Expression operand, ResultTypes result, ElementReadExpression errorValue, ReturnStatement failureReturn) : Expression(node)
{
    public Expression Operand { get; } = operand;

    public ResultTypes Result { get; } = result;

    public ElementReadExpression ErrorValue { get; } = errorValue;

    public ReturnStatement FailureReturn { get; } = failureReturn;

    public override IMistType Type => Result.Success;
}