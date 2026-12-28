using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct SourceAccess(SourcePlace Place, AccessDirection ValueDirection, bool ReadsHolder = true)
{
    public AccessDirection Direction => Place.WriteThrough is null ? ValueDirection : AccessDirection.Read;
    public bool ReadsValue => ValueDirection.HasFlag(AccessDirection.Read);
    public AccessorSlot Slot => AccessorSlot.Of(Place);
    public bool Reads => Direction.HasFlag(AccessDirection.Read);
    public Property? PropertyRead => Reads ? Slot.Property : null;
    public Indexer? IndexerRead => Reads ? Slot.Indexer : null;
    public IEnumerable<PropertyAccessor> Accessors => Slot.Accessors(Direction);
    public IndexCalls? Index => Place.Index is { } index ? new IndexCalls(index) : null;
    public Expression? ReceiverAccess => Slot.Receiver is not null ? Place.Site : null;

    public static SourceAccess Of(object site, AccessDirection direction = AccessDirection.Read, bool readsHolder = true)
    {
        return new(SourcePlace.Of(site), direction, readsHolder);
    }

    public static bool IsValueStorage(Expression expression)
    {
        return SourcePlace.Of(expression) is { Field: not null } or { Backing: not null } or { Index.Indexer: null }
            && (OwnedTypes.IsValueHolder(expression.Type) || Origins.HeldInOptional(expression.Type));
    }
}

internal sealed class SourceAccesses
{
    private readonly Dictionary<object, Expression> targets = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Expression> storage = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> holders = new(ReferenceEqualityComparer.Instance);

    public void Include(SourceUse use)
    {
        foreach(var write in use.Writes)
        {
            Record(targets, write.Target, write);
            Record(storage, write.Storage, write);
            var place = write.Destination.Place;
            if(place.WriteThrough is not null || place.Call is not null)
            {
                continue;
            }

            for(var hop = place.Receiver; hop is not null && SourceAccess.IsValueStorage(hop); hop = SourcePlace.Of(hop).Receiver)
            {
                _ = holders.Add(hop);
            }
        }
    }

    private static void Record(Dictionary<object, Expression> writers, Expression target, SourceWrite write)
    {
        if(write.OldRead is not null || !writers.ContainsKey(target))
        {
            writers[target] = write.Site;
        }
    }

    public SourceUse At(object site)
    {
        return SourceUse.Of(site, storage.GetValueOrDefault(site), holders.Contains(site));
    }

    public SourceUse Named(object site)
    {
        return SourceUse.Of(site, targets.GetValueOrDefault(site), holders.Contains(site));
    }
}