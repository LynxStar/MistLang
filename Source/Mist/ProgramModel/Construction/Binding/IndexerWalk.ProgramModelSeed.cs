using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct ReachedIndexer
{
    public IIndexer Indexer { get; }
    public IReadOnlyList<IConstructedType> Path { get; }

    public ReachedIndexer(IIndexer indexer, IReadOnlyList<IConstructedType> path)
    {
        Indexer = indexer;
        Path = path;
    }
}

internal interface IConditionalRead
{
    bool IsOwned { get; }
    bool IsCopiedSlot { get; }
    bool CopiesOrAliases { get; }
}

internal interface IIndexerSite
{
    IEqualityComparer<IMistType> IdentityComparer { get; }
    IReadOnlyList<IConstructedType> EmptyPath { get; }
    IReadOnlyList<IConstructedType> Append(IReadOnlyList<IConstructedType> path, IConstructedType construction);
    IReadOnlyList<IIndexer> Declared(IMemberType member);
    IIndexer? Projected(IMemberType member);
    IMistType Construction(IReadOnlyList<IConstructedType> path);
    bool SameContext(IMistType left, IMistType right);
    string? Signature(IIndexer indexer, IReadOnlyList<IConstructedType> path);
    IConditionalRead? Condition(IIndexer indexer, IReadOnlyList<IConstructedType> path);
}

internal readonly struct IndexerReach
{
    public IMistType Type { get; }
    public IReadOnlyList<IConstructedType> Path { get; }
    public bool Projected { get; }

    public IndexerReach(IMistType node, IReadOnlyList<IConstructedType> path, bool projected)
    {
        Type = node;
        Path = path;
        Projected = projected;
    }
}

internal sealed class IndexerWalk
{
    private readonly IIndexerSite site;
    private readonly List<ReachedIndexer> found;
    private readonly Queue<IndexerReach> pending;
    private readonly HashSet<IMistType> seen;
    private readonly Dictionary<IMistType, List<IReadOnlyList<IConstructedType>>> visited;

    private IndexerWalk(IIndexerSite site)
    {
        this.site = site;
        found = new List<ReachedIndexer>();
        pending = new Queue<IndexerReach>();
        seen = new HashSet<IMistType>(site.IdentityComparer);
        visited = new Dictionary<IMistType, List<IReadOnlyList<IConstructedType>>>(site.IdentityComparer);
    }

    public static IMistType Unwrapped(IMistType written)
    {
        var current = written;
        while(true)
        {
            if(current is ITypeAlias named && named.AliasedType is IMistType aliased)
            {
                current = aliased;
            }
            else if(current is IRefinedType refined)
            {
                current = refined.BaseType;
            }
            else
            {
                return current;
            }
        }
    }

    public static List<ReachedIndexer> Reach(IMistType receiver, bool projected, IIndexerSite site)
    {
        var walk = new IndexerWalk(site);
        walk.pending.Enqueue(new IndexerReach(Unwrapped(receiver), site.EmptyPath, projected));
        while(walk.pending.Count > 0)
        {
            walk.Visit(walk.pending.Dequeue());
        }

        return walk.Readable();
    }

    public static bool Available(IConditionalRead? read)
    {
        return read is not IConditionalRead condition
            || ((condition.IsOwned || condition.IsCopiedSlot) && condition.CopiesOrAliases);
    }

    private void Visit(IndexerReach reach)
    {
        if(reach.Type is ITypeParameter parameter)
        {
            if(seen.Add(parameter))
            {
                foreach(var constraint in parameter.Constraints)
                {
                    if(constraint is ITypeConstraint nominal)
                    {
                        Enqueue(nominal.ConstraintType, reach.Path, reach.Projected);
                    }
                }
            }

            return;
        }

        var definition = reach.Type;
        if(definition is IConstructedType closed)
        {
            definition = closed.Definition;
        }

        if(definition is IMemberType member && Collect(member, reach))
        {
            EnqueueBases(member, reach.Path);
        }
    }

    private bool Collect(IMemberType member, IndexerReach reach)
    {
        if(!visited.ContainsKey(member))
        {
            visited[member] = [reach.Path];
            foreach(var indexer in site.Declared(member))
            {
                found.Add(new ReachedIndexer(indexer, reach.Path));
            }

            if(reach.Projected && site.Projected(member) is IIndexer range)
            {
                found.Add(new ReachedIndexer(range, reach.Path));
            }

            return true;
        }

        var earlier = visited[member];
        if(!IsFurther(member, reach.Path, earlier))
        {
            return false;
        }

        earlier.Add(reach.Path);
        found.AddRange(Further(site.Declared(member), reach.Path));
        return true;
    }

    private bool IsFurther(
        IMemberType member, IReadOnlyList<IConstructedType> path, List<IReadOnlyList<IConstructedType>> earlier)
    {
        if(member is not IAbstractType || member.TypeParameters.Count == 0)
        {
            return false;
        }

        var steps = 0;
        foreach(var step in path)
        {
            if(ReferenceEquals(step.Definition, member))
            {
                steps++;
            }
        }

        if(steps != 1)
        {
            return false;
        }

        foreach(var other in earlier)
        {
            if(other.Count == 0)
            {
                return false;
            }
        }

        var construction = site.Construction(path);
        foreach(var other in earlier)
        {
            if(site.SameContext(site.Construction(other), construction))
            {
                return false;
            }
        }

        return true;
    }

    private List<ReachedIndexer> Further(IReadOnlyList<IIndexer> declared, IReadOnlyList<IConstructedType> path)
    {
        var further = new List<ReachedIndexer>();
        foreach(var indexer in declared)
        {
            var signature = site.Signature(indexer, path);
            var repeated = false;
            foreach(var other in found)
            {
                if(ReferenceEquals(other.Indexer, indexer) && SameSignature(site.Signature(indexer, other.Path), signature))
                {
                    repeated = true;
                    break;
                }
            }

            if(!repeated)
            {
                further.Add(new ReachedIndexer(indexer, path));
            }
        }

        return further;
    }

    private static bool SameSignature(string? left, string? right)
    {
        if(left is string first && right is string second)
        {
            return first == second;
        }

        return left is null && right is null;
    }

    private void EnqueueBases(IMemberType member, IReadOnlyList<IConstructedType> path)
    {
        if(member is IConcreteType concrete && concrete.BaseType is IMistType parent)
        {
            Enqueue(parent, path, false);
        }

        foreach(var edge in member.BaseAbstractTypes)
        {
            var definition = edge;
            if(edge is IConstructedType closed)
            {
                definition = closed.Definition;
            }

            if(MemberTraversal.Searches(member, definition))
            {
                Enqueue(edge, path, false);
            }
        }
    }

    private void Enqueue(IMistType edge, IReadOnlyList<IConstructedType> path, bool projected)
    {
        var extended = path;
        if(edge is IConstructedType step)
        {
            extended = site.Append(path, step);
        }

        pending.Enqueue(new IndexerReach(edge, extended, projected));
    }

    private List<ReachedIndexer> Readable()
    {
        var readable = new List<ReachedIndexer>(found.Count);
        foreach(var reached in found)
        {
            if(Available(site.Condition(reached.Indexer, reached.Path)))
            {
                readable.Add(reached);
            }
        }

        return readable;
    }

    public static List<IIndexer> Distinct(List<ReachedIndexer> reached)
    {
        var known = new HashSet<IIndexer>();
        var distinct = new List<IIndexer>(reached.Count);
        foreach(var each in reached)
        {
            if(known.Add(each.Indexer))
            {
                distinct.Add(each.Indexer);
            }
        }

        return distinct;
    }

    public static List<ReachedIndexer> Constructed(List<ReachedIndexer> reached)
    {
        var known = new HashSet<IIndexer>();
        var constructed = new List<ReachedIndexer>();
        foreach(var each in reached)
        {
            var path = each.Path;
            if(path.Count > 0 && known.Add(each.Indexer))
            {
                constructed.Add(each);
            }
        }

        return constructed;
    }

    public static List<ReachedIndexer> Several(IReadOnlyList<IIndexer> indexers, List<ReachedIndexer> reached)
    {
        var several = new List<ReachedIndexer>();
        var distinct = Distinct(reached);
        if(distinct.Count == reached.Count)
        {
            return several;
        }

        var groups = new Dictionary<IIndexer, List<ReachedIndexer>>();
        foreach(var each in reached)
        {
            if(!groups.ContainsKey(each.Indexer))
            {
                groups[each.Indexer] = new List<ReachedIndexer>();
            }

            groups[each.Indexer].Add(each);
        }

        var asked = new HashSet<IIndexer>(indexers);
        foreach(var indexer in distinct)
        {
            if(groups[indexer].Count > 1 && asked.Contains(indexer))
            {
                several.AddRange(groups[indexer]);
            }
        }

        return several;
    }
}