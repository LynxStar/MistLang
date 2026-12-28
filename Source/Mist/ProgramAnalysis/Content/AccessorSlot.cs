using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct AccessorSlot(Expression? Receiver, Property? Property, Indexer? Indexer)
{
    public object? Owner => (object?)Property ?? Indexer;
    public PropertyAccessor? Getter => Property?.Getter ?? Indexer?.Getter;
    public PropertyAccessor? Setter => Property?.Setter ?? Indexer?.Setter;

    public static AccessorSlot Of(object node)
    {
        return node switch
        {
            MemberAccessExpression { Member: PropertyResult found } access => new(access.Receiver, found.Property, null),
            PropertyReferenceExpression bare => new(null, bare.Property, null),
            ExtensionPropertyAccessExpression extension => new(extension.Receiver, extension.Property, null),
            IndexExpression index => new(index.Receiver, null, index.Indexer),
            _ => default,
        };
    }

    public object? StorageCall(Expression target)
    {
        return target switch
        {
            IndexExpression index => ForeignMembers.IndexerOf(index),
            ExtensionPropertyAccessExpression => Property,
            _ => Property is { IsProjectedStorage: false } ? Property : null,
        };
    }

    public PropertyAccessor? OnStorage(bool written)
    {
        return written ? Setter ?? Getter : Getter;
    }

    public static Property? Initialized(ObjectInitializerAssignment entry)
    {
        return entry is { Add: null, Member: PropertyResult { Property: { Setter: not null } property } } ? property : null;
    }

    public static PropertyAccessor? Read(object member)
    {
        return member switch
        {
            Property property => property.Getter,
            Indexer indexer => indexer.Getter,
            _ => null,
        };
    }

    public IEnumerable<PropertyAccessor> Accessors(AccessDirection direction)
    {
        return Selected(Getter, Setter, direction);
    }

    public static IEnumerable<PropertyAccessor> Selected(PropertyAccessor? read, PropertyAccessor? write, AccessDirection direction)
    {
        if(direction.HasFlag(AccessDirection.Read) && read is { } getter)
        {
            yield return getter;
        }

        if(direction.HasFlag(AccessDirection.Write) && write is { } setter)
        {
            yield return setter;
        }
    }
}

internal readonly record struct IndexCalls(IndexExpression Site)
{
    public Property? FromEnd => Site.FromEnd?.Count;
    public Property? Count => FromEnd ?? Site.Slice?.Count;
    public Indexer? Indexer => Site.Indexer ?? Site.FromEnd?.Indexer ?? Site.Slice?.Indexer;
    public Method? Slice => Site.Slice?.Method;
    public object? Slicing => (object?)Slice ?? Site.Slice?.Indexer;
    public Property? RequiredCount => Site.FromEnd is null && Site.Index is RangeExpression { Start: var start, End: { } end }
        && (start is null || start.Type.FullyQualifiedName != WellKnownTypes.Index.FullyQualifiedName)
        && end.Type.FullyQualifiedName != WellKnownTypes.Index.FullyQualifiedName ? null : Count;

    public object? Storage => Site.Slice is null ? ForeignMembers.IndexerOf(Site) : Slicing;
    public Property? ReadCount => Site.Indexer is null ? Count : FromEnd;

    public object? Read(bool readsTarget)
    {
        if(Site.Indexer is { } direct)
        {
            return readsTarget ? direct : null;
        }

        return FromEnd is null ? Slicing : null;
    }

    public IEnumerable<object> Potential()
    {
        if(Count is { } count)
        {
            yield return count;
        }

        if(Slicing is { } slice)
        {
            yield return slice;
        }
    }
}