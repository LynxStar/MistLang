using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Whether two tuple types are certainly different types at run time. A tuple is a struct, so <c>(Object, int)</c> never
/// holds a <c>(string, int)</c> although each element converts. An element or a width a closing decides, a dependent slot
/// and two delegates are left undecided, since .NET may give both sides one type.
/// </summary>
internal static class TupleClosings
{
    public static bool Differ(IMistType held, IMistType tested, TypeInterner interner)
    {
        return interner.Emitted.Elements(interner.Emitted.Stored(held, interner)) is { } first
            && interner.Emitted.Elements(interner.Emitted.Stored(tested, interner)) is { } second
            && !first.Concat(second).Any(element => element is SpreadType)
            && (first.Count != second.Count || first.Zip(second).Any(pair => ElementsDiffer(pair.First, pair.Second, interner)));
    }

    private static bool ElementsDiffer(IMistType held, IMistType tested, TypeInterner interner)
    {
        held = interner.Emitted.Stored(held, interner);
        tested = interner.Emitted.Stored(tested, interner);

        if(interner.Emitted.Elements(held) is not null && interner.Emitted.Elements(tested) is not null)
        {
            return Differ(held, tested, interner);
        }

        if(IsObject(held, interner) || IsObject(tested, interner))
        {
            return IsObject(held, interner) != IsObject(tested, interner) && !IsOpen(IsObject(held, interner) ? tested : held);
        }

        return !IsUndecided(held) && !IsUndecided(tested)
            && (DelegateShape.Of(held) is null || DelegateShape.Of(tested) is null)
            && !interner.Emitted.IsSame(held, tested, interner);
    }

    private static bool IsObject(IMistType type, TypeInterner interner)
    {
        return interner.Emitted.IsRoot(type) || (interner.Emitted.IsDynamic(type) && UnknownViews.IsClosedWithUnknown(type));
    }

    private static bool IsOpen(IMistType type)
    {
        return type is AssociatedType or ErrorType or NotProjectedType || CastAnalyzer.TypeParameters(type).Any();
    }

    private static bool IsUndecided(IMistType type)
    {
        return IsOpen(type) || HasDependentSlot(type);
    }

    private static bool HasDependentSlot(IMistType type)
    {
        return (type is ConstructedType { Definition: IHasTypeParameters declared } constructed
                && !WellKnownTypes.HasErasedLength(constructed.Definition) && declared.TypeParametersList.Exists(slot => slot.IsDependent))
            || CastAnalyzer.Nested(type).Any(HasDependentSlot);
    }
}