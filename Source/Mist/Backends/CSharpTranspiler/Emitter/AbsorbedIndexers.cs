using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The indexers a derived struct declares again for its ancestors, root first. One with a suspending accessor is left
/// out because <see cref="AsyncAccessorReceiver.InheritedIndexerPosition(StructType, IMistType)"/> refuses every use of
/// it. So are indexers the base clause closes to one C# signature: C# admits only one of them on the struct, and
/// keeping either would answer calls bound to the other.
/// </summary>
internal static class AbsorbedIndexers
{
    public static IReadOnlyList<(Indexer Indexer, IReadOnlyList<ConstructedType> Path)> Of(StructType type, FlattenedStruct flattened)
    {
        var inherited = flattened.Ancestors.SelectMany(ancestor => ancestor.Definition.IndexersList.Select(indexer => (Indexer: indexer, ancestor.Path))).ToList();
        if(inherited.Count == 0)
        {
            return [];
        }

        var taken = type.IndexersList.Select(indexer => Signature(indexer, []))
            .Concat(inherited.Select(each => Signature(each.Indexer, each.Path)))
            .CountBy(signature => signature, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

        return inherited.FindAll(each => taken[Signature(each.Indexer, each.Path)] == 1
            && !AsyncPromotion.IsPromoted(each.Indexer.Getter) && !AsyncPromotion.IsPromoted(each.Indexer.Setter));
    }

    private static string Signature(Indexer indexer, IReadOnlyList<ConstructedType> path)
    {
        using var closed = TypeEmitter.Substituting(path);
        return $"{OverloadNames.Marker(indexer)}({string.Join(",", indexer.ParametersList.Select(OverloadNames.ParameterKey))})";
    }
}