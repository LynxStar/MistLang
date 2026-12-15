using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ClosingRootLabels
{
    private readonly Dictionary<object, int> heads = new(ReferenceEqualityComparer.Instance);

    public string Root(IMistType type)
    {
        var label = Label(type);
        return type is LiftedType { Value: TypePackValue pack }
            ? $"{label}[{string.Join(",", pack.Elements.Select(Label).Distinct().Order(StringComparer.Ordinal))}]"
            : label;
    }

    private string Label(IMistType type)
    {
        object head = type switch
        {
            ConstructedType construction => construction.Definition,
            RefinedType refined => refined.Declaration,
            LiftedType { Value: TypePackValue } => typeof(TypePackValue),
            _ => type.GetType(),
        };
        return $"{Head(head)}/{OwnedTypes.DisciplineOf(type)}/{OwnedTypes.Substructural(type)}/{OwnedTypes.UndroppedTuple(type)}";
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