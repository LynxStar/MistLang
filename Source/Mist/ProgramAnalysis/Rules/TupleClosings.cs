using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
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
        return EmittedType.Elements(EmittedType.Stored(held, interner)) is { } first
            && EmittedType.Elements(EmittedType.Stored(tested, interner)) is { } second
            && !first.Concat(second).Any(element => element is SpreadType)
            && (first.Count != second.Count || first.Zip(second).Any(pair => ElementsDiffer(pair.First, pair.Second, interner)));
    }

    private static bool ElementsDiffer(IMistType held, IMistType tested, TypeInterner interner)
    {
        held = EmittedType.Stored(held, interner);
        tested = EmittedType.Stored(tested, interner);

        if(EmittedType.Elements(held) is not null && EmittedType.Elements(tested) is not null)
        {
            return Differ(held, tested, interner);
        }

        if(IsObject(held) || IsObject(tested))
        {
            return IsObject(held) != IsObject(tested) && !IsOpen(IsObject(held) ? tested : held);
        }

        return !IsUndecided(held) && !IsUndecided(tested)
            && (DelegateShape.Of(held) is null || DelegateShape.Of(tested) is null)
            && !EmittedType.IsSame(held, tested, interner);
    }

    private static bool IsObject(IMistType type)
    {
        return EmittedType.IsRoot(type) || (EmittedType.IsDynamic(type) && UnknownViews.IsClosedWithUnknown(type));
    }

    private static bool IsOpen(IMistType type)
    {
        return type is TypeParameter or SpreadType or ErrorType or NotProjectedType or ConstructedType { Definition: TypeParameter }
            || CastAnalyzer.Nested(type).Any(IsOpen);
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