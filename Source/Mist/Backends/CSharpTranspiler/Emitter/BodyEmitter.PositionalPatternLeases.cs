using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private readonly record struct PatternLocationBinding(LocalVariable Local, IMistType Type, Func<string, string>? Project = null);

    private static IEnumerable<PatternLocationBinding> PositionalLocationBindings(
        Pattern pattern, IMistType source, Func<string, string>? project = null)
    {
        if(project is not null && pattern.Binding is { } binding)
        {
            yield return new PatternLocationBinding(binding, source, project);
        }

        var nested = pattern switch
        {
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(part => PositionalLocationBindings(part, source, project)),
            TuplePattern { OpenPack: null, TestedType: null, MovesScrutinee: false } tuple => TupleLocationBindings(tuple, source, project),
            _ => [],
        };

        foreach(var location in nested)
        {
            yield return location;
        }
    }

    private static IEnumerable<PatternLocationBinding> TupleLocationBindings(
        TuplePattern tuple, IMistType source, Func<string, string>? project)
    {
        var payload = OptionalPatternSubject(source);
        if(TypeNameEmitter.TupleSlots(payload ?? source) is not { } slots || slots.Count != tuple.Elements.Count)
        {
            yield break;
        }

        for(var i = 0; i < slots.Count; i++)
        {
            var member = ValueTupleNesting.Path(i);
            foreach(var binding in PositionalLocationBindings(tuple.Elements[i], slots[i], projectElement))
            {
                yield return binding;
            }

            string projectElement(string root)
            {
                var location = project?.Invoke(root) ?? root;
                if(payload is not null)
                {
                    LifetimeLowering.RequireRuntime();
                    location = StoredLocations.Of(location, source, payload)!;
                }

                return $"{location}.{member}";
            }
        }
    }
}