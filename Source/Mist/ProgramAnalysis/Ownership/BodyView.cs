using System.Collections.Immutable;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Everything a row may ask beyond its own node: the Tier each name is held at, written or the one inference
/// is trying; how the body holds <c>this</c>; which node takes a node; and the signatures of what the body
/// calls. A row asks nothing else, and never for a body it calls (ownership-v3 Requirement 21.5).
/// <see cref="Body"/> is the root that is the member's whole body, where its <see cref="Parameters"/> end:
/// a chain argument and an initializer are roots too, and end none.
/// </summary>
internal sealed record BodyView(Func<LocalVariable, Holder> TierOf, Holder This, Func<object, object?> Taker, Signatures Signatures, CloneDerivation Clones)
{
    public static object ThisRoot { get; } = new();

    public static Place ThisPlace => new(ThisRoot);

    public ImmutableArray<LocalVariable> Parameters { get; init; } = [];

    public object? Body { get; init; }

    public static Func<object, object?> TakersOf(IEnumerable<object> roots)
    {
        var takers = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);

        foreach(var node in roots.SelectMany(BodyWalker.DescendantsAndSelf))
        {
            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                _ = takers.TryAdd(child, node);
            }
        }

        return node => takers.GetValueOrDefault(node);
    }

    public Holder HolderOf(Place place)
    {
        if(place.Root is LocalVariable local)
        {
            return TierOf(local);
        }

        return ReferenceEquals(place.Root, ThisRoot) ? This : Holder.Owner;
    }

    public Statement? StatementOf(object node)
    {
        for(var at = node; at is not null; at = Taker(at))
        {
            if(at is Statement statement)
            {
                return statement;
            }
        }

        return null;
    }

    public object RootOf(object node)
    {
        var root = node;

        while(Taker(root) is { } taker)
        {
            root = taker;
        }

        return root;
    }

    public bool IsOwnedValue(IMistType type)
    {
        return OwnedTypes.IsOwnedValue(type, Clones);
    }
}