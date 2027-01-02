using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class OptionalLifting
{
    public static IMistType Lift(IMistType type, IMistType voidType, TypeInterner interner)
    {
        var constituents = OptionalDecisions.LiftConstituents(type, voidType, OptionalTypeFacts.Instance);
        return constituents is null ? type : interner.GetOrCreateUnionType(constituents);
    }

    public static IMistType NonVoidPortion(IMistType type, TypeInterner interner)
    {
        var constituents = OptionalDecisions.NonVoidConstituents(type, OptionalTypeFacts.Instance);
        return constituents is null ? type : interner.GetOrCreateUnionType(constituents);
    }
}