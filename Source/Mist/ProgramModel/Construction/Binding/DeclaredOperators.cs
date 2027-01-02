using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal class DeclaredOperators(IReadOnlyList<Int128?>? constants, TypeInterner? interner) : IDeclaredOperators
{
    public OperatorOutcome Select(OperatorKind kind, IReadOnlyList<IMistType> operands)
    {
        var (selected, tied) = OperatorSelection.Select(kind, operands, constants, interner);
        return new OperatorOutcome(selected, tied);
    }

    public IMistType ReturnType(IOperatorCandidate chosen)
    {
        return ((ClosedOperator)chosen).ReturnType;
    }
}

internal sealed class BinaryOperators(Func<WellKnownType, IMistType> wellKnown, IReadOnlyList<Int128?>? constants, TypeInterner? interner)
    : DeclaredOperators(constants, interner), IBinaryOperators
{
    private readonly TypeInterner? interner = interner;

    public IMistType Known(string name)
    {
        return wellKnown(WellKnownTypes.PrimitiveTypes.First(type => type.FullyQualifiedName == name));
    }

    public bool JoinsText(IMistType operand)
    {
        return interner is not null && interner.Emitted.JoinsText(operand, interner);
    }
}