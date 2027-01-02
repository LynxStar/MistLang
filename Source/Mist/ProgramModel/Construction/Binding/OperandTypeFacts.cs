using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class OperandTypeFacts : IOperandTypeFacts
{
    public OperandForm FormOf(IMistType operand)
    {
        return operand switch
        {
            ErrorType => OperandForm.Failed,
            NotProjectedType or MethodGroupType => OperandForm.Unplaced,
            UnknownType => OperandForm.Unknown,
            AnonymousType => OperandForm.Anonymous,
            _ => OperandForm.Ordinary,
        };
    }

    public IMistType? Carried(IMistType operand)
    {
        return operand switch
        {
            LiftedType lifted => lifted.Type,
            UnknownValueType value => value.Domain,
            CapturedValue captured => captured.Domain,
            _ => null,
        };
    }

    public IEnumType? DeclaredEnum(IMistType operand)
    {
        return EnumClosings.Declared(operand);
    }

    public bool IsPackedEnum(IEnumType declared)
    {
        return ((EnumType)declared).Packing is not null;
    }

    public IMistType? EnumUnderlying(IMistType operand)
    {
        return EnumClosings.Underlying(operand);
    }

    public bool Same(IMistType left, IMistType right)
    {
        return TypeIdentity.Same(left, right);
    }

    public bool IsIdentity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool IsPacked(IMistType operand)
    {
        return PackedStorage.IsPacked(operand);
    }

    public bool IsRefStruct(IMistType operand)
    {
        return RefStructs.Is(operand);
    }
}