using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TypePairs
{
    public static bool Construction(ConstructedType left, ConstructedType right, Func<IMistType, IMistType, bool> same,
        Func<ConstructedType?, bool>? missingOwner = null, bool ownerFirst = false)
    {
        return TypePairing.Construction(left, right, same, missingOwner is null ? null : owner => missingOwner((ConstructedType)owner), ownerFirst);
    }

    public static bool Tuple(ITupleType left, ITupleType right, Func<IMistType, IMistType, bool> same)
    {
        return TypePairing.Tuple(left, right, same);
    }

    public static bool Pack(TypePackValue left, TypePackValue right, Func<IMistType, IMistType, bool> same)
    {
        return TypePairing.Pack(TypeParts.Elements(left).Items, TypeParts.Elements(right).Items, same);
    }

    public static bool Signature(IFunctionType left, IFunctionType right, Func<IMistType, IMistType, bool> same, bool inputsFirst = false)
    {
        return TypePairing.Signature(left, right, same, inputsFirst);
    }

    public static bool InOrder(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, Func<IMistType, IMistType, bool> same)
    {
        return TypePairing.InOrder(left, right, same);
    }

    public static bool SameConstituents(IUnionType left, IUnionType right, Func<IMistType, IMistType, bool> same)
    {
        return TypePairing.SameConstituents(left, right, same);
    }

    public static bool CoveredBy(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, Func<IMistType, IMistType, bool> same,
        bool reverse = false)
    {
        return TypePairing.CoveredBy(left, right, same, reverse);
    }
}