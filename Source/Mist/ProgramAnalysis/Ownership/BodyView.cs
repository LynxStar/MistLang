using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Everything a row may ask beyond its own node, and never for a body it calls (ownership-v3 Requirement 21.5).
/// <see cref="TierOf"/> is the Tier a name writes, or the one inference is trying. <see cref="Body"/> is the
/// root that is the member's whole body, where its <see cref="Parameters"/> end: a chain argument and an
/// initializer are roots too, and end none.
/// <see cref="Order"/> is source order over the roots, which is what picks one reason among several.
/// <see cref="Context"/> holds what context holds for the body under no name of its own, each as the root of
/// its Place with the Tier it is held at: a context type the member reads and no <c>with</c> block of the body
/// installs, as <c>Scope</c>, at the Tier the member's own signature gives that read; and a <c>with</c> block
/// that names no binding and installs a Lease, at the Tier ownership-v3 Requirement 20.8 gives its scope.
/// <see cref="Returns"/> says how the value of a <see cref="Body"/> that is an expression leaves the member:
/// null where it does not, as in a member with no result, and otherwise as a <c>return</c> of it would.
/// <see cref="Initializes"/> is the field or property whose initializer the one root is: that root is no
/// <see cref="Body"/>, and its value is stored there.
/// </summary>
internal sealed record BodyView(FlowGraphs Graphs, Func<LocalVariable, Holder> TierOf, Holder This, Func<object, object?> Taker, Signatures Signatures, CloneDerivation Clones)
{
    public static object ThisRoot { get; } = new();

    public static Place ThisPlace => new(ThisRoot);

    public static bool IsReceiver(object root)
    {
        return ReferenceEquals(root, ThisRoot) || root is LocalVariable { IsReceiver: true };
    }

    public ImmutableArray<LocalVariable> Parameters { get; init; } = [];

    public (object Owner, IMistType Type)? Receiver { get; init; }

    public bool InConstructor { get; init; }

    public bool ReturnsWholeLoan { get; init; }

    public LocalVariable? ReturnedLoan { get; init; }

    public Func<LocalReferenceExpression, Int128?> SlotIndex { get; init; } = _ => null;

    public bool HasTrackedElementStores { get; init; }

    public object? Body { get; init; }

    public Func<object, int> Order { get; init; } = _ => 0;

    public Func<LocalVariable, object?> DeclarationOf { get; init; } = _ => null;

    public ImmutableArray<Installed> Context { get; init; } = [];

    public BodyResult? Returns { get; init; }

    public object? Initializes { get; init; }

    public IMistType? StoredType { get; init; }

    public TypeParameter? ReadCondition { get; init; }

    public static BodyView Over(FlowGraphs flowGraphs, IReadOnlyList<object> roots, Func<LocalVariable, Holder> tierOf, Holder self, Signatures signatures, CloneDerivation clones)
    {
        var order = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var declarations = new Dictionary<LocalVariable, object>(ReferenceEqualityComparer.Instance);

        var trackedElementStores = false;

        foreach(var node in roots.SelectMany(Within))
        {
            _ = order.TryAdd(node, order.Count);
            trackedElementStores |= (node is InvocationExpression call && (call.Method?.SourceDeclaration ?? call.Method) is { EmptyStorageConditions.Count: > 0 })
                || (SourceWrite.Assignment(node)?.Target is IndexExpression { Indexer: null } index
                && (BorrowedElements.In(index.Receiver.Type) || (index.Type is UnionType
                    && OwnedTypes.DroppableArrayElement(index.Receiver.Type, clones) is not null)));

            foreach(var local in Declared(node))
            {
                _ = declarations.TryAdd(local, node);
            }
        }

        return new BodyView(flowGraphs, tierOf, self, TakersOf(roots), signatures, clones)
        {
            HasTrackedElementStores = trackedElementStores,
            Order = node => order.GetValueOrDefault(node is TupleElement element ? element.Tuple : node, int.MaxValue),
            DeclarationOf = local => declarations.GetValueOrDefault(local),
        };
    }

    public static Func<object, object?> TakersOf(IEnumerable<object> roots)
    {
        var known = roots.ToHashSet(ReferenceEqualityComparer.Instance);
        var takers = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);

        foreach(var node in known.SelectMany(Within))
        {
            foreach(var child in Under(node))
            {
                _ = takers.TryAdd(child, node);
            }

            // A capture's declaration is a flow step of the node that wrote it, though no walk reaches it.
            foreach(var capture in SlotCapture.Of(node))
            {
                _ = takers.TryAdd(capture.Declaration, node);
            }
        }

        return node => node is TupleElement element ? element.Tuple
            : takers.TryGetValue(node, out var taker) ? taker
            : known.Contains(node) ? null
            : throw new InvalidOperationException($"ICE: {node.GetType().Name} is no node of this body, so nothing is known of what takes it.");
    }

    public Holder HolderOf(Place place)
    {
        var tier = place.Root switch
        {
            LocalVariable local => TierOf(local),
            Installed installed => installed.Tier,
            var root when ReferenceEquals(root, ThisRoot) => This,
            _ => Holder.Owner,
        };

        foreach(var step in place.Path)
        {
            if(BorrowedElements.ProjectedLease(step) is { } loan)
            {
                tier = (tier, loan.Ownership) switch
                {
                    (Holder.ReadonlyRef, _) or (_, OwnershipKind.ReadonlyRef) => Holder.ReadonlyRef,
                    (Holder.Frozen, _) or (_, OwnershipKind.Frozen) => Holder.Frozen,
                    (_, OwnershipKind.Borrowed) => Holder.Borrowed,
                    _ => tier,
                };
            }
        }

        return tier;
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
        return !ReadsCopy(type) && OwnedTypes.IsOwnedValue(type, Clones);
    }

    public bool ReadsCopy(IMistType type)
    {
        return ReadCondition is { } slot && ReferenceEquals(OptionalUnion.InnerType(type) ?? type, slot);
    }

    private static IEnumerable<object> Within(object root)
    {
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            yield return node;

            if(node is TypeTestPattern { Refinement: { } refinement })
            {
                foreach(var inner in Within(refinement))
                {
                    yield return inner;
                }
            }
        }
    }

    private static IEnumerable<object> Under(object node)
    {
        return node is TypeTestPattern { Refinement: { } refinement } ? BodyWalker.ChildrenOf(node).Append(refinement) : BodyWalker.ChildrenOf(node);
    }

    private static IEnumerable<LocalVariable> Declared(object node)
    {
        return node switch
        {
            LocalDeclarationStatement declaration => [declaration.Local],
            ForEachStatement loop => [loop.Variable],
            TupleDeconstructionStatement deconstruction => deconstruction.Targets,
            WithBlockStatement { Binding: { } binding } => [binding],
            LocalFunctionStatement function => function.Parameters,
            LambdaExpression lambda => lambda.Parameters,
            Pattern { Binding: { } binding } => [binding],
            _ => [],
        };
    }
}

internal readonly record struct BodyResult(IMistType? Type, bool IsRef);