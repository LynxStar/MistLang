using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

/// <summary>
/// A null argument represents a spread whose count the binder proves. A null target represents an open
/// or mismatched pack, judged as a whole by <see cref="Unpaired"/>. Flattened collection arguments target
/// <see cref="ParamsCollection"/>'s element; closed value-pack arguments target their positional element.
/// </summary>
internal static class ArgumentTargets
{
    public static bool HasPack(IReadOnlyList<Parameter>? parameters)
    {
        return parameters is not null && ValuePack.FlattenedSlot(parameters) is not null;
    }

    public static IReadOnlyList<IMistType?>? Of(
        IReadOnlyList<Parameter>? declared, IReadOnlyList<IMistType> closed, IReadOnlyList<IMistType?> arguments, TypeInterner interner,
        CallForm? form = null)
    {
        if(Absorbed(declared, closed, arguments) is not { } slot)
        {
            if(declared is not null && declared.Count == closed.Count && ValuePack.OmittedDefaults(declared, arguments.Count) > 0)
            {
                return ValuePack.AcceptsCount(declared, arguments.Count) ? [.. closed.Take(arguments.Count)] : null;
            }

            return !HasPack(declared)
                ? closed.Count == arguments.Count ? closed : null
                : null;
        }

        var targets = new IMistType?[arguments.Count];

        for(var i = 0; i < arguments.Count; i++)
        {
            var parameter = ArgumentInput.Slot(declared, arguments.Count, i);

            targets[i] = parameter == slot.Parameter ? Element(slot, arguments, i, interner, form) : closed[parameter];
        }

        return targets;
    }

    public static UnpairedSlot? Unpaired(
        IReadOnlyList<Parameter>? declared, IReadOnlyList<IMistType> closed, IReadOnlyList<IMistType?> arguments, TypeInterner interner)
    {
        if(Absorbed(declared, closed, arguments) is not { } slot
            || Elements(slot.Type) is not { } elements
            || (elements.Count == slot.Count && !elements.Any(element => element is SpreadType)))
        {
            return null;
        }

        var passed = arguments.Skip(slot.Parameter).Take(slot.Count).ToList();

        return passed.Contains(null)
            ? null
            : new UnpairedSlot(interner.GetOrCreateTupleType(passed!), slot.Type, slot.Parameter, slot.Count);
    }

    private static IMistType? Element(Slot slot, IReadOnlyList<IMistType?> arguments, int index, TypeInterner interner, CallForm? form)
    {
        if(ParamsCollection.ElementOf(slot.Type) is { } element)
        {
            if(slot.Count != 1 || arguments[index] is not { } alone)
            {
                return element;
            }

            if(form is { } selected && selected.TakesCollectionWhole(index) is { } whole)
            {
                // A lone candidate can win unchecked. Keep the collection diagnostic if its element cannot take the argument.
                if(selected.UncheckedElement && Assignability.Judge(alone, element, interner) is not null)
                {
                    return ParamsCollection.IsHandedWhole(alone) ? slot.Type : element;
                }

                return whole ? slot.Type : element;
            }

            return ParamsCollection.IsHandedWhole(alone) && Assignability.Judge(alone, element, interner) is not null
                ? slot.Type
                : element;
        }

        return Elements(slot.Type) is { } elements && elements.Count == slot.Count && !elements.Any(each => each is SpreadType)
            ? elements[index - slot.Parameter]
            : null;
    }

    private static Slot? Absorbed(IReadOnlyList<Parameter>? declared, IReadOnlyList<IMistType> closed, IReadOnlyList<IMistType?> arguments)
    {
        if(declared is null || declared.Count != closed.Count || ValuePack.FlattenedSlot(declared) is not { } flattened)
        {
            return null;
        }

        var count = ArgumentInput.Collected(declared.Count, arguments.Count);

        return count < 0 ? null : new Slot(flattened, closed[flattened], count);
    }

    private static IReadOnlyList<IMistType>? Elements(IMistType type)
    {
        return type switch
        {
            INamedTupleType named => named.Underlying.ElementTypes,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }

    private readonly record struct Slot(int Parameter, IMistType Type, int Count);
}

internal sealed record UnpairedSlot(IMistType From, IMistType To, int First, int Count);