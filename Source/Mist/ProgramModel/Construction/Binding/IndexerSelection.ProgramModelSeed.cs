using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IPositionSite
{
    bool IsReadable(IIndexer indexer);
    IMistType ParameterType(ReachedIndexer reached);
    bool IsIndex(IMistType written);
    bool IsInt(IMistType written);
}

internal interface ICountSite
{
    LookupResult Find(string name);
    bool IsInt(IMistType written);
    bool IsReadable(PropertyResult found);
}

internal interface IIndexerChoice
{
    IIndexer? Selected { get; }
    bool IsAmbiguous { get; }
    bool TakesArgument { get; }
}

internal interface IIndexerOverloads
{
    bool IsProjected(IIndexer indexer);
    IIndexer Close(ReachedIndexer reached);
    IReadOnlyList<IConstructedType> PathOf(IIndexer selected);
    IIndexerChoice Written(IReadOnlyList<IIndexer> candidates);
    IIndexerChoice Projected(IReadOnlyList<IIndexer> candidates);
    IIndexerChoice Position(IReadOnlyList<IIndexer> candidates);
}

internal readonly struct IndexerDecision
{
    public IIndexerChoice Choice { get; }
    public IIndexer? Declaration { get; }
    public IReadOnlyList<IConstructedType>? Path { get; }

    public IndexerDecision(IIndexerChoice choice, IIndexer? declaration, IReadOnlyList<IConstructedType>? path)
    {
        Choice = choice;
        Declaration = declaration;
        Path = path;
    }
}

internal sealed class IndexerSelection
{
    private readonly IReadOnlyList<IIndexer> indexers;
    private readonly bool isRange;
    private readonly bool isIndex;
    private readonly IIndexerOverloads overloads;

    public IndexerSelection(IReadOnlyList<IIndexer> indexers, bool isRange, bool isIndex, IIndexerOverloads overloads)
    {
        this.indexers = indexers;
        this.isRange = isRange;
        this.isIndex = isIndex;
        this.overloads = overloads;
    }

    public static ReachedIndexer? Position(List<ReachedIndexer> reached, IPositionSite site)
    {
        ReachedIndexer? position = null;
        foreach(var each in reached)
        {
            if(ReadsPosition(each.Indexer, site))
            {
                var written = site.ParameterType(each);
                if(site.IsIndex(written))
                {
                    return each;
                }

                if(position is null && site.IsInt(written))
                {
                    position = each;
                }
            }
        }

        return position;
    }

    private static bool ReadsPosition(IIndexer indexer, IPositionSite site)
    {
        return !indexer.Modifiers.IsStatic && indexer.Parameters.Count == 1 && site.IsReadable(indexer);
    }

    public static PropertyResult? Count(ICountSite site)
    {
        if(Counted(site, "Length") is PropertyResult length)
        {
            return length;
        }

        return Counted(site, "Count");
    }

    private static PropertyResult? Counted(ICountSite site, string name)
    {
        if(site.Find(name) is PropertyResult found && site.IsInt(found.Declared.Type) && site.IsReadable(found))
        {
            return found;
        }

        return null;
    }

    public static IMistType? SoleParameter(List<ReachedIndexer> reached, Func<ReachedIndexer, IMistType> written)
    {
        IMistType? sole = null;
        foreach(var each in reached)
        {
            var indexer = each.Indexer;
            if(indexer.Parameters.Count == 1)
            {
                var closed = written(each);
                if(sole is IMistType known && !ReferenceEquals(known, closed))
                {
                    return null;
                }

                sole = closed;
            }
        }

        return sole;
    }

    public IndexerDecision Decide(List<ReachedIndexer> closings)
    {
        if(closings.Count == 0)
        {
            return new IndexerDecision(Among(indexers), null, null);
        }

        var repeated = new HashSet<IIndexer>();
        var copies = new List<IIndexer>(closings.Count);
        foreach(var each in closings)
        {
            _ = repeated.Add(each.Indexer);
            copies.Add(overloads.Close(each));
        }

        var candidates = new List<IIndexer>();
        foreach(var indexer in indexers)
        {
            if(!repeated.Contains(indexer))
            {
                candidates.Add(indexer);
            }
        }

        candidates.AddRange(copies);
        var choice = Among(candidates);
        if(choice.Selected is IIndexer selected)
        {
            for(var i = 0; i < copies.Count; i++)
            {
                if(ReferenceEquals(copies[i], selected))
                {
                    return new IndexerDecision(choice, closings[i].Indexer, closings[i].Path);
                }
            }

            return new IndexerDecision(choice, selected, overloads.PathOf(selected));
        }

        return new IndexerDecision(choice, null, null);
    }

    private IIndexerChoice Among(IReadOnlyList<IIndexer> candidates)
    {
        var declared = candidates;
        if(isRange)
        {
            declared = Ranges(candidates, false);
        }

        var choice = overloads.Written(declared);
        if(isRange && !choice.IsAmbiguous && !choice.TakesArgument)
        {
            var projected = Ranges(candidates, true);
            if(projected.Count > 0)
            {
                return overloads.Projected(projected);
            }
        }

        if(isIndex && choice.Selected is null)
        {
            return overloads.Position(declared);
        }

        return choice;
    }

    private List<IIndexer> Ranges(IReadOnlyList<IIndexer> candidates, bool projected)
    {
        var ranges = new List<IIndexer>();
        foreach(var candidate in candidates)
        {
            if(overloads.IsProjected(candidate) == projected)
            {
                ranges.Add(candidate);
            }
        }

        return ranges;
    }
}