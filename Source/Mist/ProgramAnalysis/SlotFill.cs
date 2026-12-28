using System.Collections.Concurrent;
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

internal readonly record struct OrdinaryChoice<T>(T? Selected, T? First, bool Ambiguous = false) where T : class;

// A declaration binds its own mappings and retained overload. Possible calls see mappings across
// the declaring abstract and the first compatible overload, even when the contract rejects it.
internal sealed class SlotChoice<T>(T? qualified, IEnumerable<MemberMapping> mappings, Func<MemberMapping, T?> match,
    Func<OrdinaryChoice<T>> ordinary) where T : class
{
    private readonly Lazy<OrdinaryChoice<T>> fallback = new(ordinary);
    private readonly Lazy<ConcurrentDictionary<MemberMapping, T?>> candidates = new(() => new(1, 1));

    public bool Ambiguous => fallback.Value.Ambiguous;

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

        return Mapped(mappings.Where(mapping => ReferenceEquals(PurityJudge.DefinitionOf(mapping.Declarer), owner))) ?? fallback.Value.First;
    }

    private T? Mapped(IEnumerable<MemberMapping> eligible)
    {
        foreach(var mapping in eligible)
        {
            if(candidates.Value.GetOrAdd(mapping, match) is { } answer)
            {
                return answer;
            }
        }

        return null;
    }
}