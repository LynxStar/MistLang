using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class InferenceUses : IFlowLattice<ImmutableDictionary<LocalVariable, int>>
{
    private const int Active = 1;
    private const int Left = 2;
    private const int HandedOff = 4;

    private readonly IReadOnlyDictionary<LocalVariable, IReadOnlyCollection<LocalVariable>> sources;
    private readonly Dictionary<LocalVariable, Block> homes;
    private readonly Dictionary<LocalVariable, Expression> mutations = new(ReferenceEqualityComparer.Instance);

    private InferenceUses(object root, IReadOnlyDictionary<LocalVariable, IReadOnlyCollection<LocalVariable>> sources)
    {
        this.sources = sources;
        homes = new(ReferenceEqualityComparer.Instance);
        foreach(var block in BodyWalker.DescendantsAndSelf(root).OfType<Block>())
        {
            foreach(var local in block.Statements.SelectMany(LocalOwnership.Declared))
            {
                _ = homes.TryAdd(local, block);
            }
        }
    }

    public HashSet<LocalVariable> Later { get; } = [];

    public HashSet<LocalVariable> Overlapping { get; } = [];

    public HashSet<LocalVariable> MutatingOverlap { get; } = [];

    public HashSet<LocalVariable> ReadAfterHandOff { get; } = [];

    public Expression? Mutation(LocalVariable local)
    {
        return mutations.GetValueOrDefault(local);
    }

    public static InferenceUses Of(object root, IReadOnlyDictionary<LocalVariable, IReadOnlyCollection<LocalVariable>> sources, FlowGraph graph)
    {
        var uses = new InferenceUses(root, sources);
        var mutating = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var rebound = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var tiers = new ThisTiers();
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression target })
            {
                _ = rebound.Add(target);
            }

            if(node is not InvocationExpression call)
            {
                continue;
            }

            if(call.Method is { } method && tiers.Required(method) >= ThisTier.Borrowed && ThisTiers.ReceiverOf(call) is { } receiver)
            {
                mutating.UnionWith(BodyWalker.DescendantsAndSelf(receiver).OfType<LocalReferenceExpression>());
            }

            for(var i = 0; call.Parameters is { } parameters && i < parameters.Count && i < call.Arguments.Count; i++)
            {
                if(parameters[i].Modifier.Ownership == OwnershipKind.Borrowed)
                {
                    mutating.UnionWith(BodyWalker.DescendantsAndSelf(call.Arguments[i]).OfType<LocalReferenceExpression>());
                }
            }
        }

        uses.Walk(graph, mutating, rebound);
        return uses;
    }

    private void Walk(FlowGraph graph, HashSet<Expression> mutating, HashSet<Expression> rebound)
    {
        var uses = this;
        FlowSolution<ImmutableDictionary<LocalVariable, int>>.Solve(graph, uses, ImmutableDictionary<LocalVariable, int>.Empty)
            .Replay((state, step) =>
            {
                if(step is { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression reference } && !rebound.Contains(reference))
                {
                    if((state.GetValueOrDefault(reference.Local) & HandedOff) != 0)
                    {
                        _ = uses.ReadAfterHandOff.Add(reference.Local);
                    }

                    foreach(var (local, active) in state)
                    {
                        if(uses.SourcesOf(local).Contains(reference.Local))
                        {
                            _ = uses.Later.Add(local);
                            if((active & Active) != 0)
                            {
                                _ = uses.Overlapping.Add(local);
                                if(mutating.Contains(reference))
                                {
                                    uses.Mutated(local, reference);
                                }
                            }
                        }
                    }
                }
                else if(step.Kind == FlowStepKind.Evaluate)
                {
                    IReadOnlyList<Expression> targets = step.Node switch
                    {
                        AssignmentExpression { Target: not LocalReferenceExpression } assignment => [assignment.Target],
                        CompoundAssignmentExpression compound => [compound.Target],
                        _ => [.. Exchanges.Written(step.Node).Where(written => written is not LocalReferenceExpression)],
                    };

                    foreach(var target in targets)
                    {
                        var written = BodyWalker.DescendantsAndSelf(target).OfType<LocalReferenceExpression>().Select(reference => reference.Local).ToHashSet();
                        foreach(var (local, active) in state)
                        {
                            if((active & Active) != 0 && uses.SourcesOf(local).Any(written.Contains))
                            {
                                _ = uses.Later.Add(local);
                                _ = uses.Overlapping.Add(local);
                                uses.Mutated(local, target);
                            }
                        }
                    }
                }
            });

        foreach(var nested in graph.Nested.Values)
        {
            Walk(nested, mutating, rebound);
        }
    }

    private IReadOnlyCollection<LocalVariable> SourcesOf(LocalVariable local)
    {
        return sources.TryGetValue(local, out var found) ? found : [];
    }

    private void Mutated(LocalVariable local, Expression at)
    {
        _ = MutatingOverlap.Add(local);
        _ = mutations.TryAdd(local, at);
    }

    public ImmutableDictionary<LocalVariable, int> Join(ImmutableDictionary<LocalVariable, int> left, ImmutableDictionary<LocalVariable, int> right)
    {
        foreach(var (local, state) in right)
        {
            left = left.SetItem(local, left.GetValueOrDefault(local) | state);
        }

        return left;
    }

    public bool Same(ImmutableDictionary<LocalVariable, int> left, ImmutableDictionary<LocalVariable, int> right)
    {
        return left.Count == right.Count && left.All(pair => right.GetValueOrDefault(pair.Key) == pair.Value);
    }

    public ImmutableDictionary<LocalVariable, int> Transfer(ImmutableDictionary<LocalVariable, int> state, FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration } when sources.ContainsKey(declaration.Local)
                => state.SetItem(declaration.Local, Active),
            { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: var target }
                => Introduced(HandedOffBySplit(state, deconstruction), target),
            { Kind: FlowStepKind.Evaluate, Node: CloneExpression { PendingFrom: { } from, PendingInto: null } } when sources.ContainsKey(from)
                => state.SetItem(from, state.GetValueOrDefault(from) | HandedOff),
            { Kind: FlowStepKind.Leave, Node: Block block } => state.SetItems(state.Where(pair => homes.GetValueOrDefault(pair.Key) == block).Select(pair => new KeyValuePair<LocalVariable, int>(pair.Key, Left))),
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression reference } }
                => Rebound(state, reference.Local),
            { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression { Target: LocalReferenceExpression incremented } }
                => Rebound(state, incremented.Local),
            { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }
                => Exchanges.Written(step.Node).OfType<LocalReferenceExpression>().Aggregate(state, (current, written) => Rebound(current, written.Local)),
            _ => state,
        };
    }

    private ImmutableDictionary<LocalVariable, int> Introduced(ImmutableDictionary<LocalVariable, int> state, LocalVariable? target)
    {
        return target is not null && sources.ContainsKey(target) ? state.SetItem(target, Active) : state;
    }

    private ImmutableDictionary<LocalVariable, int> HandedOffBySplit(ImmutableDictionary<LocalVariable, int> state, TupleDeconstructionStatement deconstruction)
    {
        return deconstruction.LeaseSplit?.Elements.OfType<CloneExpression>().Select(clone => clone.PendingFrom).FirstOrDefault() is { } from && sources.ContainsKey(from)
            ? state.SetItem(from, state.GetValueOrDefault(from) | HandedOff)
            : state;
    }

    private ImmutableDictionary<LocalVariable, int> Rebound(ImmutableDictionary<LocalVariable, int> state, LocalVariable written)
    {
        state = state.RemoveRange(state.Keys.Where(local => SourcesOf(local).Contains(written)));
        return state.TryGetValue(written, out var known) ? state.SetItem(written, known & ~HandedOff) : state;
    }
}