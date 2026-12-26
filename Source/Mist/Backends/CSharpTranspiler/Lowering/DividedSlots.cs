using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The methods some call closes with values of one slot from two places. A copy finds a slot's value by the slot alone, so
/// it can hold one value of each. Bare nested types written in one body share the value of that body, and a type parameter
/// brings the value its own method was closed with, so the parameters of one method agree unless a call divides them too.
/// A copied type is handed no value for a slot its own arguments bring, so its methods cannot be handed that slot either,
/// nor can those of an abstract or struct it closes with its own parameter, whose bodies are restated in the copy.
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
            .Select(closing => (Method: (Method)closing.Definition, Reached: closing.Arguments.SelectMany(SlotSensitivity.Reached).ToList()))
            .Where(call => call.Reached.Count > 0).ToList();
        var restated = closings.Where(closing => closing.Definition is AbstractType or StructType).SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments))
            .SelectMany(fill => TypeParameterReach.Collect(fill.Second).Where(passed => passed.DeclaringMethod is null).Select(passed => (Parameter: fill.First, Passed: passed)))
            .ToLookup(fill => fill.Parameter, fill => fill.Passed, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var divided = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var before = -1;

        while(divided.Count != before)
        {
            before = divided.Count;
            divided.UnionWith(calls.Where(call => divides(call.Method, call.Reached)).Select(call => call.Method));

            foreach(var (slot, answer) in answers)
            {
                if(divided.Contains(slot) || divided.Contains(answer))
                {
                    divided.UnionWith([slot, answer]);
                }
            }
        }

        SpikeReport.Count("DividedSlots", divided.Count);
        return divided;

        bool divides(Method method, List<TypeParameter> reached)
        {
            var origins = new Dictionary<TypeParameter, object>(ReferenceEqualityComparer.Instance);
            foreach(var host in answers.Where(link => ReferenceEquals(link.Slot, method)).Select(link => link.Answer).Prepend(method).SelectMany(hosts))
            {
                foreach(var slot in host.TypeParametersList.SelectMany(parameter => bringing(parameter, new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance))))
                {
                    origins[slot] = host;
                }
            }

            return reached.SelectMany(from).Any(read => !origins.TryAdd(read.Slot, read.Origin) && !ReferenceEquals(origins[read.Slot], read.Origin));
        }

        IEnumerable<TypeParameter> bringing(TypeParameter parameter, HashSet<TypeParameter> seen)
        {
            return seen.Add(parameter)
                ? brought[parameter].Where(slot => !ReferenceEquals(slot, parameter)).Concat(restated[parameter].SelectMany(passed => bringing(passed, seen))) : [];
        }

        static IEnumerable<MemberType> hosts(Method method)
        {
            for(var host = method.DeclaringType; host is not null; host = host.DeclaringType as MemberType)
            {
                yield return host;
            }
        }

        IEnumerable<(TypeParameter Slot, object Origin)> from(TypeParameter reached)
        {
            object origin = reached.DeclaringMethod is { } method && !divided.Contains(method) ? method : reached;
            var own = SlotRoutes.IsValueRouted(reached) ? [(reached, brought)] : Array.Empty<(TypeParameter, object)>();
            return brought[reached].Select(slot => (slot, origin)).Concat(own);
        }
    }
}