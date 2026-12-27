using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed record DefaultConstructor(ImmutableArray<string> Fields, int Tags)
{
    public static ILookup<IMistType, Construct> Uses(ClosedProgram program)
    {
        return program.Declarations.SelectMany(type => type.Members).SelectMany(member => Allocations(member.Body.Block))
            .ToLookup(creation => creation.Type, Defaultability.ClosingComparer);
    }

    private static IEnumerable<Construct> Allocations(LoweredBlock block)
    {
        foreach(var operation in StepWalk.Statements(block).Select(StepWalk.OperationOf))
        {
            if(operation is Construct { DefaultFields.Count: > 0 } creation)
            {
                yield return creation;
            }

            if(StepWalk.FunctionOf(operation) is { } function)
            {
                foreach(var nested in Allocations(function.Block))
                {
                    yield return nested;
                }
            }
        }
    }

    public static DefaultConstructor? Choose(ClosedType type, IEnumerable<Construct> uses)
    {
        if(uses.FirstOrDefault() is not { } first)
        {
            return null;
        }

        var fields = first.DefaultFields;
        if(uses.Any(use => !use.DefaultFields.SequenceEqual(fields)))
        {
            throw new UnsupportedConstructException($"different default storage selections on {type.Type.Name}");
        }

        var arities = type.Members.Select(member => member.Signature.Key.Declaration).OfType<Constructor>()
            .Select(ctor => ctor.ParametersList.Count).ToHashSet();
        var tags = 1;
        while(arities.Contains(fields.Count + tags))
        {
            tags++;
        }

        return new DefaultConstructor([.. fields], tags);
    }
}