using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class UnsizedArray
{
    public static IMistType? Of(IMistType type, TypeInterner interner)
    {
        return LengthErasure.Unsized(type, new LengthBindingFacts(interner));
    }

    public static bool IsWithin(IMistType from, IMistType to, TypeInterner interner)
    {
        return LengthErasure.IsWithin(from, to, new LengthBindingFacts(interner));
    }
}