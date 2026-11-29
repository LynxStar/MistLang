using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Flow;

// A compile holds its bodies' graphs and inferred ownership strongly under one weak entry for its model, ambient on the thread
// while analysis or emission runs so that a consumer handed only a body reaches them. A weak entry per body is a handle every
// collection visits, so only a body outside any compile gets one.
internal sealed class FlowGraphs(Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? build = null)
{
    private static readonly ConditionalWeakTable<ProgramModelClass, FlowGraphs> Compiles = new();

    private static readonly FlowGraphs Unowned = new() { Loose = new(), LoosePending = new() };

    private static readonly CloneDerivation NoClones = new([]);

    [ThreadStatic]
    private static FlowGraphs? entered;

    private readonly ConcurrentDictionary<object, Body> held = new(ReferenceEqualityComparer.Instance);

    private readonly ConcurrentDictionary<CloneExpression, object> walkedPending = new(ReferenceEqualityComparer.Instance);

    private Dictionary<object, object>? members;
    private bool building;

    private Dictionary<CloneExpression, object>? modelPending;

    private IReadOnlySet<Storm.Runtime.SyntaxNode>? refusedClosings;

    private ConditionalWeakTable<object, Body>? Loose { get; init; }

    private ConditionalWeakTable<CloneExpression, object>? LoosePending { get; init; }

    private ProgramModelClass? Model { get; init; }

    public static FlowGraphs Shared => entered ?? Unowned;

    public CloneDerivation Clones => Model?.Clones ?? NoClones;

    public ContextReads Reads
    {
        get
        {
            if(field is null && !building)
            {
                building = true;
                try
                {
                    field = Model is null ? ContextReads.Empty : ContextReads.Of(Model);
                }
                finally
                {
                    building = false;
                    Forget();
                }
            }

            return ContextReads.Provisional ?? field ?? ContextReads.Empty;
        }

        init;
    }

    private void Forget()
    {
        foreach(var body in held.Values)
        {
            body.Ownership = null;
            body.HandOuts = null;
            body.Refused = null;
        }
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(Compiles.GetValue(model, static compiled => new FlowGraphs { Model = compiled }));
    }

    public static IDisposable Enter(FlowGraphs graphs)
    {
        var scope = new Scope(entered);
        entered = graphs;
        return scope;
    }

    public FlowGraph GraphOf(object root)
    {
        return Of(root).Graph;
    }

    public LocalOwnership OwnershipOf(object root, Func<object, LocalOwnership> infer)
    {
        var body = Of(root);
        if(body.Ownership is { } known)
        {
            return known;
        }

        var inferred = infer(root);

        return Interlocked.CompareExchange(ref body.Ownership, inferred, null) ?? inferred;
    }

    public IReadOnlySet<Expression> HandOutsOf(object root, Func<object, IReadOnlySet<Expression>> refused)
    {
        var body = Of(root);
        if(body.HandOuts is { } known)
        {
            return known;
        }

        var found = refused(root);

        return Interlocked.CompareExchange(ref body.HandOuts, found, null) ?? found;
    }

    public IReadOnlySet<Expression> RefusedOf(object root, Func<object, IReadOnlySet<Expression>> refused)
    {
        var body = Of(root);
        if(body.Refused is { } known)
        {
            return known;
        }

        var found = refused(root);

        return Interlocked.CompareExchange(ref body.Refused, found, null) ?? found;
    }

    /// <summary>
    /// Whether the instantiation written or inferred at the node is refused (MIST0536 and its kin), so that a value it yields is
    /// counted as owned by its users and the refusal is the only report.
    /// </summary>
    public bool RefusesClosing(Storm.Runtime.SyntaxNode? node)
    {
        return node is not null && Model is not null && LazyInitializer.EnsureInitialized(ref refusedClosings,
            () => Rules.OwnedTypeArguments.RefusedAt(Model.ConstructorConstraintClosures.Closings.Concat(Model.ConstructorConstraintClosures.OpenClosings), Clones)).Contains(node);
    }

    public object? MemberOf(object root)
    {
        if(Model is null)
        {
            return null;
        }

        members ??= SourceBodies.Of(Model).Where(body => body.Member is not null)
            .GroupBy(body => body.Root, ReferenceEqualityComparer.Instance).ToDictionary(group => group.Key!, group => group.First().Member!, ReferenceEqualityComparer.Instance);
        return members.GetValueOrDefault(root);
    }

    public object? DecidingRootOf(CloneExpression clone)
    {
        if(Model is not null)
        {
            var decided = LazyInitializer.EnsureInitialized(ref modelPending, () => PendingIn(Model));
            if(decided.TryGetValue(clone, out var root))
            {
                return root;
            }
        }

        if(LoosePending is not null)
        {
            return LoosePending.TryGetValue(clone, out var loose) ? loose : null;
        }

        return walkedPending.GetValueOrDefault(clone);
    }

    private static Dictionary<CloneExpression, object> PendingIn(ProgramModelClass model)
    {
        var found = new Dictionary<CloneExpression, object>(ReferenceEqualityComparer.Instance);
        foreach(var body in SourceBodies.Of(model))
        {
            foreach(var clone in BodyWalker.DescendantsAndSelf(body.Root).OfType<CloneExpression>().Where(clone => clone.IsPending))
            {
                _ = found.TryAdd(clone, body.Root);
            }
        }

        return found;
    }

    public void Register(object root)
    {
        _ = Of(root);
    }

    private Body Of(object root)
    {
        if(Known(root) is { } known)
        {
            return known;
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case CloneExpression { IsPending: true } clone when LoosePending is not null:
                    LoosePending.AddOrUpdate(clone, root);
                    break;
                case CloneExpression { IsPending: true } clone:
                    walkedPending[clone] = root;
                    break;
                case LambdaExpression lambda when((object?)lambda.Body ?? lambda.Result) is { } body:
                    _ = Built(body, lambda, lambda.Parameters);
                    break;
                case LocalFunctionStatement function:
                    _ = Built(function.Body, function, function.Parameters);
                    break;
                case AsyncBlockExpression asyncBlock:
                    _ = Built(asyncBlock.Body, asyncBlock, []);
                    break;
            }
        }

        return Built(root, null, []);
    }

    private Body Built(object root, object? introducer, IReadOnlyList<LocalVariable> introduced)
    {
        if(Known(root) is { } known)
        {
            return known;
        }

        var body = new Body(build is not null
            ? build(root, introducer, introduced)
            : FlowGraphBuilder.Build(root, introducer, introduced, Nested));

        return Loose is null ? held.GetOrAdd(root, body) : Loose.GetOrAdd(root, body);
    }

    private FlowGraph Nested(object root, object? introducer, IReadOnlyList<LocalVariable> introduced)
    {
        return Built(root, introducer, introduced).Graph;
    }

    private Body? Known(object root)
    {
        if(Loose is null)
        {
            return held.GetValueOrDefault(root);
        }

        return Loose.TryGetValue(root, out var body) ? body : null;
    }

    private sealed class Body(FlowGraph graph)
    {
        public LocalOwnership? Ownership;

        public IReadOnlySet<Expression>? HandOuts;

        public IReadOnlySet<Expression>? Refused;

        public FlowGraph Graph { get; } = graph;
    }

    private sealed class Scope(FlowGraphs? outer) : IDisposable
    {
        public void Dispose()
        {
            entered = outer;
        }
    }
}