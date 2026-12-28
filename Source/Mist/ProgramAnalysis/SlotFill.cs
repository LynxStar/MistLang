using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal enum SlotDispatch
{
    Instance,
    Qualified,
    Mapped,
    DerivedClone,
    SynthesizedDrop,
    NativeOverride,
    StaticInterface,
}

internal abstract record MethodImplementation(TypeSubstitution Target, SlotDispatch Dispatch);

internal sealed record SynthesizedAnswer(ConcreteType Receiver, TypeSubstitution Target)
    : MethodImplementation(Target, SlotDispatch.SynthesizedDrop);

internal sealed record SlotFill(SlotMember Slot, SlotMember Filler, TypeSubstitution Source, TypeSubstitution Target, SlotDispatch Dispatch)
{
    public PropertyAccessor? Getter => Exposes(Slot.Getter) ? Filler.Getter : null;
    public PropertyAccessor? Setter => Exposes(Slot.Setter) ? Filler.Setter : null;

    private bool Exposes(PropertyAccessor? accessor)
    {
        return accessor is not null && (Dispatch != SlotDispatch.StaticInterface || accessor.IsClrStaticInterfaceSlot);
    }

    public IEnumerable<(PropertyAccessor Slot, PropertyAccessor Answer)> Accessors()
    {
        if(Getter is { } getter)
        {
            yield return (Slot.Getter!, getter);
        }

        if(Setter is { } setter)
        {
            yield return (Slot.Setter!, setter);
        }
    }
}

// A declaration binds its own mappings and retained overload. Possible calls see mappings across
// the declaring abstract and the first compatible overload, even when the contract rejects it.
internal sealed class SlotChoice<T>(T? qualified, IEnumerable<MemberMapping> mappings, Func<MemberMapping, T?> match,
    Func<(T? Selected, T? First)> ordinary) where T : class
{
    private readonly IEnumerable<MemberMapping> all = mappings;
    private readonly Lazy<(T? Selected, T? First)> fallback = new(ordinary);
    private readonly Lazy<Dictionary<MemberMapping, Lazy<T?>>> candidates = new(() =>
        mappings.Distinct().ToDictionary(mapping => mapping, mapping => new Lazy<T?>(() => match(mapping))));

    public T? Selected(ConformanceDeclaration? declaration)
    {
        return qualified ?? (declaration is null ? null : Mapped(declaration.Mappings)) ?? fallback.Value.Selected;
    }

    public T? Possible(MemberType? owner, Func<T, bool>? supplies = null)
    {
        if(qualified is not null && (supplies is null || supplies(qualified)))
        {
            return qualified;
        }

        return Mapped(all.Where(mapping => ReferenceEquals(PurityJudge.DefinitionOf(mapping.Declarer), owner))) ?? fallback.Value.First;
    }

    private T? Mapped(IEnumerable<MemberMapping> eligible)
    {
        foreach(var mapping in eligible)
        {
            if(candidates.Value[mapping].Value is { } answer)
            {
                return answer;
            }
        }

        return null;
    }
}