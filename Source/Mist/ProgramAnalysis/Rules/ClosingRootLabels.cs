using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ClosingRootLabels
{
    private readonly Dictionary<object, int> heads = new(ReferenceEqualityComparer.Instance);

    public string Root(IMistType type)
    {
        return Label(type);
    }

    private string Label(IMistType type)
    {
        object head = type switch
        {
            ConstructedType construction => construction.Definition,
            RefinedType refined => refined.Declaration,
            UnionType or ITupleType or FunctionType or LiftedType { Value: TypePackValue } => type.GetType(),
            _ => type,
        };
        var label = $"{Head(head)}/{OwnedTypes.DisciplineOf(type)}/{OwnedTypes.Substructural(type)}/{OwnedTypes.UndroppedTuple(type)}";
        return type is LiftedType { Value: TypePackValue pack } ? $"{label}[{string.Join(",", pack.Elements.Select(Label))}]" : label;
    }

    private int Head(object head)
    {
        if(!heads.TryGetValue(head, out var identity))
        {
            identity = heads.Count;
            heads.Add(head, identity);
        }

        return identity;
    }
}