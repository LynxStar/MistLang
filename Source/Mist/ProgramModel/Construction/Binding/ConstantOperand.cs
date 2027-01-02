using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class ConstantOperand(Expression expression) : IConstantOperand
{
    private Dictionary<EnumMember, object?>? read;

    public IMistType Type => expression.Type;

    public IConstantOperand? IdentityOperand => expression is AsExpression { Kind: AsConversionKind.Identity } same ? new ConstantOperand(same.Operand) : null;

    public IReadOnlyList<IConstantOperand>? Arms => expression is SwitchExpression choice
        ? [.. choice.Arms.Select(arm => new ConstantOperand(arm.Result))]
        : null;

    public Int128? Written()
    {
        return ConstantConversion.IntegerConstant(expression);
    }

    public Int128? Evaluate()
    {
        read = [];
        return DefaultConstant.Evaluate(expression, read, operatorOperand: true) as Int128?;
    }

    public bool AwaitsMember()
    {
        return read is not null && read.Keys.Any(member => member.Value is null or UnresolvedExpression);
    }
}