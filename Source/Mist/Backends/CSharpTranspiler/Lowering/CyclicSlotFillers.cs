using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The generic types whose C# name would contain itself. A construction passes what its argument fills each associated
/// type with (<see cref="SlotLift.Fillers"/>), so a conformer that fills a slot with a construction over itself gives
/// that construction an endless argument list. A copy emitted for its closing passes no filler, which ends the name.
/// </summary>
internal sealed class CyclicSlotFillers(TypeInterner interner, IEnumerable<(Method Method, IReadOnlyList<IMistType> Arguments)> calls)
{
    private readonly Dictionary<MemberType, bool> passing = [];

    private List<IMistType>? roots;

    public bool Require(HashSet<MemberType> required)
    {
        roots ??= [.. interner.ConstructedTypes.Where(type => Passes(type.Definition)), .. calls.SelectMany(call => SlotLift.Fillers(call.Arguments, call.Method.TypeParametersList))];

        var finished = new HashSet<string>(StringComparer.Ordinal);
        var before = required.Count;

        foreach(var root in roots)
        {
            while(Cycle(root, [], finished, required) is { } cycle)
            {
                required.UnionWith(cycle);
            }
        }

        return required.Count > before;
    }

    private List<MemberType>? Cycle(IMistType type, List<ConstructedType> path, HashSet<string> finished, HashSet<MemberType> required)
    {
        if(type is not ConstructedType { Definition: MemberType definition } constructed || !Passes(definition))
        {
            return Cycle(Parts(type), path, finished, required);
        }

        if(required.Contains(definition) || finished.Contains(constructed.FullyQualifiedName))
        {
            return null;
        }

        var start = path.FindIndex(earlier => ClosedContainment.RepeatsArgument(earlier, constructed));
        if(start >= 0)
        {
            return [.. path.Skip(start).Select(earlier => (MemberType)earlier.Definition)];
        }

        path.Add(constructed);
        var cycle = Cycle(Parts(constructed).Concat(SlotLift.Fillers(constructed.TypeArguments, definition.TypeParametersList)), path, finished, required);
        path.RemoveAt(path.Count - 1);

        if(cycle is null)
        {
            _ = finished.Add(constructed.FullyQualifiedName);
        }

        return cycle;
    }

    private List<MemberType>? Cycle(IEnumerable<IMistType> parts, List<ConstructedType> path, HashSet<string> finished, HashSet<MemberType> required)
    {
        return parts.Select(part => Cycle(part, path, finished, required)).FirstOrDefault(cycle => cycle is not null);
    }

    private bool Passes(IMistType type)
    {
        if(type is not MemberType { TypeParametersList.Count: > 0 } definition)
        {
            return false;
        }

        if(!passing.TryGetValue(definition, out var passes))
        {
            passes = SlotLift.Synthesized(definition).Count > 0;
            passing.Add(definition, passes);
        }

        return passes;
    }

    private static IEnumerable<IMistType> Parts(IMistType type)
    {
        return BodyEmitter.Unaliased(type) switch
        {
            IQualifiedType qualified => [qualified.ReferentType],
            ConstructedType { Enclosing: { } enclosing } constructed => CarrierVisibility.Parts(constructed).Append(enclosing),
            var written => CarrierVisibility.Parts(written),
        };
    }
}