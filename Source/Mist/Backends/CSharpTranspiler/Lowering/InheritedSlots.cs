using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// One value-routed slot of an ancestor a struct absorbs: the member the struct answers it with, and the value
/// that member reads. <see cref="Written"/> is false when the struct already declares that member with that value.
/// </summary>
internal sealed record InheritedSlot(TypeParameter Slot, string Name, string Value, bool Written)
{
    public IMistType? Witnessed { get; init; }

    public bool Contested { get; init; }
}

/// <summary>
/// The members a flattened struct answers its ancestors' value-routed slots and closing witnesses with. An absorbed
/// member reads an ancestor's slot by its hidden name, so a struct carries one member per name: a slot whose name the struct already
/// declares with the same value (a struct passing its own slot to its base, or every link of a chain passing one
/// slot down) is that member, and one whose name is taken by another value takes a fresh name the absorbed
/// members read through <see cref="SlotReach.OfInherited"/>. Those members are the instance's, so a static has
/// neither: an absorbed static method reads the hidden parameters it is given, which also hold the struct's slots
/// its declaring type is closed with (<see cref="SlotReach.OfAbsorbedStatic"/>), and the struct's static storage
/// reads each slot's value over the struct's own (<see cref="SlotReach.OfInheritedStatics"/>).
/// </summary>
internal static class InheritedSlots
{
    public static IReadOnlyList<InheritedSlot> Of(MemberType type, DiagnosticBag diagnostics)
    {
        if(type is not StructType flattened)
        {
            return [];
        }

        var inherited = new List<(TypeParameter Slot, string Value)>();
        var witnessed = new List<IMistType?>();

        foreach(var (ancestor, _) in DefaultSynthesis.FlattenedAncestors(flattened))
        {
            var closing = SlotRoutes.ClosingFrom(type, ancestor);

            foreach(var slot in SlotRoutes.ValueRouted(ancestor))
            {
                var argument = SlotRoutes.Argument(closing, slot);
                var value = argument is null ? null : BodyEmitter.SlotValue(argument, diagnostics);
                inherited.Add((slot, value ?? EmissionDiagnostics.Fallback("slot value", $"{TypeEmitter.DeclaredName(type)}.{slot.Name}", "default")));
                witnessed.Add(null);
            }

            foreach(var parameter in ClosingWitnesses.Stored(ancestor).Except(ClosingWitnesses.Stored(type)))
            {
                var argument = SlotRoutes.Argument(closing, parameter) ?? parameter;
                inherited.Add((parameter, BodyEmitter.Witness(argument, diagnostics, slot: parameter)));
                witnessed.Add(argument);
            }
        }

        var own = SlotRoutes.Carried(type);
        var planned = Plan(own.Select(SlotRoutes.Hidden), inherited);
        var contested = planned.Where(slot => slot.Slot.IsDependent
                && (own.Contains(slot.Slot) ? slot.Name != SlotRoutes.Hidden(slot.Slot) : planned.Any(other => ReferenceEquals(other.Slot, slot.Slot) && other.Name != slot.Name)))
            .Select(slot => slot.Slot).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        return [.. planned.Zip(witnessed, (slot, argument) => slot with { Witnessed = argument, Contested = contested.Contains(slot.Slot) })];
    }

    public static IReadOnlyList<InheritedSlot> Plan(IEnumerable<string> own, IReadOnlyList<(TypeParameter Slot, string Value)> inherited)
    {
        var declared = own.ToDictionary(name => name, name => name, StringComparer.Ordinal);
        var planned = new List<InheritedSlot>();

        foreach(var (slot, value) in inherited)
        {
            var name = Named(declared, SlotRoutes.Hidden(slot), value);
            var written = declared.TryAdd(name, value);
            planned.Add(new InheritedSlot(slot, name, value, written));
        }

        return planned;
    }

    private static string Named(Dictionary<string, string> declared, string hidden, string value)
    {
        var name = hidden;

        for(var ordinal = 0; declared.TryGetValue(name, out var held) && held != value; ordinal++)
        {
            name = $"{hidden}ǀ{ordinal}";
        }

        return name;
    }
}