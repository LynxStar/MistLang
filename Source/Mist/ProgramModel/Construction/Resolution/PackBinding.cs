using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal static class PackBinding
{
    private static readonly DeclaredSlots Slots = new();

    public static bool AcceptsSpread(IReadOnlyList<TypeParameter> parameters, int argumentCount, int index)
    {
        return PackPlacement.AcceptsSpread(parameters, argumentCount, index, Slots);
    }

    public static int? AbsorbingSlot(IReadOnlyList<TypeParameter> parameters)
    {
        return PackPlacement.AbsorbingSlot(parameters, Slots);
    }

    public static TypeParameter? SlotAt(IReadOnlyList<TypeParameter> parameters, int written, int position)
    {
        return PackPlacement.SlotAt(parameters, written, position, Slots) is { } slot ? parameters[slot] : null;
    }

    public static IReadOnlyList<IMistType>? Bind(
        IReadOnlyList<TypeParameter> parameters,
        IReadOnlyList<IMistType> arguments,
        int absorbing,
        TypeInterner interner,
        IMistType packDomain)
    {
        return PackPlacement.Bind(parameters.Count, absorbing, arguments, new LiftedPacks(interner, packDomain));
    }

    private sealed class DeclaredSlots : IPackSlots
    {
        public bool IsUnbracketedPack(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).PackKind == TypePackKind.Unbracketed;
        }
    }

    private sealed class LiftedPacks(TypeInterner interner, IMistType domain) : IPackValues
    {
        public IMistType? SpreadOperand(IMistType argument)
        {
            return (argument as SpreadType)?.Operand;
        }

        public IReadOnlyList<IMistType>? Elements(IMistType candidate)
        {
            return candidate is LiftedType { Value: TypePackValue pack } ? pack.Elements : null;
        }

        public IMistType Adopt(IMistType pack)
        {
            return interner.LiftPack(domain, (TypePackValue)((LiftedType)pack).Value);
        }

        public IMistType Lift(IReadOnlyList<IMistType> elements)
        {
            return interner.LiftPack(domain, new TypePackValue(elements));
        }
    }
}