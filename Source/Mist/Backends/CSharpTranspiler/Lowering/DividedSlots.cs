using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The methods some call closes with values of one slot from two places. A copy finds a slot's value by the slot alone, so
/// it can hold one value of each. Bare nested types written in one body share the value of that body, and a type parameter
/// brings the value its own method was closed with, so the parameters of one method agree unless a call divides them too.
/// </summary>
internal static class DividedSlots
{
    public static HashSet<Method> Of(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(TypeParameter Parameter, IMistType Argument)> fills,
        IReadOnlyList<(Method Slot, Method Answer)> answers)
    {
        var brought = fills.SelectMany(fill => SlotSensitivity.Reached(fill.Argument).Where(SlotRoutes.IsValueRouted).Select(slot => (fill.Parameter, Slot: slot)))
            .ToLookup(fill => fill.Parameter, fill => fill.Slot, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var calls = closings.Where(closing => closing.Definition is Method)
            .Select(closing => (Method: (Method)closing.Definition, Reached: closing.Arguments.SelectMany(SlotSensitivity.Reached).ToList())).ToList();
        var divided = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var before = -1;

        while(divided.Count != before)
        {
            before = divided.Count;
            divided.UnionWith(calls.Where(call => divides(call.Reached)).Select(call => call.Method));

            foreach(var (slot, answer) in answers)
            {
                if(divided.Contains(slot) || divided.Contains(answer))
                {
                    divided.UnionWith([slot, answer]);
                }
            }
        }

        return divided;

        bool divides(List<TypeParameter> reached)
        {
            var origins = new Dictionary<TypeParameter, object>(ReferenceEqualityComparer.Instance);
            return reached.SelectMany(from).Any(read => !origins.TryAdd(read.Slot, read.Origin) && !ReferenceEquals(origins[read.Slot], read.Origin));
        }

        IEnumerable<(TypeParameter Slot, object Origin)> from(TypeParameter reached)
        {
            object origin = reached.DeclaringMethod is { } method && !divided.Contains(method) ? method : reached;
            var own = SlotRoutes.IsValueRouted(reached) ? [(reached, brought)] : Array.Empty<(TypeParameter, object)>();
            return brought[reached].Select(slot => (slot, origin)).Concat(own);
        }
    }
}