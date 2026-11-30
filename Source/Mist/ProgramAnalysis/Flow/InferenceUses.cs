using System.Collections.Immutable;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class InferenceUses : IFlowLattice<ImmutableDictionary<LocalVariable, int>>
{
    private const int Active = 1;
    private const int Left = 2;
    private const int HandedOff = 4;

    private readonly IReadOnlyDictionary<LocalVariable, IReadOnlyCollection<LocalVariable>> sources;
    private readonly Dictionary<LocalVariable, object> homes;
    private readonly Dictionary<LocalVariable, Expression> mutations = new(ReferenceEqualityComparer.Instance);
    private readonly LocalVariable? self;
    private readonly IReadOnlyDictionary<LocalVariable, IReadOnlyList<Place>> places;
    private readonly Dictionary<Expression, (Expression Access, Field Field)> accesses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, IReadOnlyDictionary<Field, FieldUse>> touched = new(ReferenceEqualityComparer.Instance);
    private readonly ThisTiers tiers = new();
    private readonly HashSet<LocalVariable> patterned;
    private readonly Dictionary<LocalVariable, HashSet<LocalVariable>> scrutinees = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> handOffs = new(ReferenceEqualityComparer.Instance);

    private InferenceUses(object root, IReadOnlyDictionary<LocalVariable, IReadOnlyCollection<LocalVariable>> sources, LocalVariable? self,
        IReadOnlyDictionary<LocalVariable, IReadOnlyList<Place>>? places)
    {
        this.sources = sources;
        this.self = self;
        this.places = places ?? new Dictionary<LocalVariable, IReadOnlyList<Place>>();
        homes = PatternBindings.Homes(root);
        patterned = new HashSet<LocalVariable>(homes.Keys, ReferenceEqualityComparer.Instance);
        foreach(var site in PatternBindings.Sites(BodyWalker.DescendantsAndSelf(root)))
        {
            _ = scrutinees.TryAdd(site.Binding, [.. BodyWalker.DescendantsAndSelf(site.Scrutinee).OfType<Expression>().Select(Named).OfType<LocalVariable>()]);
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            handOffs.UnionWith((CallArguments.Of(node, OwnedSlots.Clones) ?? []).Where(pair => pair.Taken is { IsRef: false, Ownership: OwnershipKind.Owned })
                .Select(pair => OwnershipAnalyzer.Unwrapped(pair.Argument)).OfType<LocalReferenceExpression>());
            if(node is InvocationExpression consuming && LocalLifetimes.ConsumesReceiver(consuming) && ThisTiers.ReceiverOf(consuming) is { } spent)
            {
                _ = handOffs.Add(OwnershipAnalyzer.Unwrapped(spent));
            }

            if(node is MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } access)
            {
                accesses[receiver] = (access, field);
            }

            if(node is not Block block)
            {
                continue;
            }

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

    public HashSet<LocalVariable> PatternUsedAfterLender { get; } = [];

    public Expression? Mutation(LocalVariable local)
    {
        return mutations.GetValueOrDefault(local);
    }

    public static InferenceUses Of(object root, IReadOnlyDictionary<LocalVariable, IReadOnlyCollection<LocalVariable>> sources, FlowGraph graph, LocalVariable? self = null,
        IReadOnlyDictionary<LocalVariable, IReadOnlyList<Place>>? places = null)
    {
        var uses = new InferenceUses(root, sources, self, places);
        var mutating = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var rebound = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var tiers = uses.tiers;
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression target })
            {
                _ = rebound.Add(target);
            }

            foreach(var (holder, setter) in Setters(node))
            {
                uses.touched[holder] = tiers.SetterUses(setter);
            }

            if(node is not InvocationExpression call)
            {
                continue;
            }

            if(call.Method is { DeclaringType: not null, DeclaringBlock: null, Body: not null, Modifiers.IsStatic: false } member)
            {
                uses.touched[ThisTiers.ReceiverOf(call) is { } on ? on : call] = tiers.FieldUses(member);
            }

            if(call.Method is { } method && tiers.Required(method) >= ThisTier.Borrowed)
            {
                if(ThisTiers.ReceiverOf(call) is { } receiver)
                {
                    mutating.UnionWith(BodyWalker.DescendantsAndSelf(receiver).OfType<Expression>().Where(uses.Names));
                }
                else if(self is not null && CallOperands.OnThis(call))
                {
                    _ = mutating.Add(call);
                }
            }

            for(var i = 0; call.Parameters is { } parameters && i < parameters.Count && i < call.Arguments.Count; i++)
            {
                if(parameters[i].Modifier.Ownership == OwnershipKind.Borrowed)
                {
                    mutating.UnionWith(BodyWalker.DescendantsAndSelf(call.Arguments[i]).OfType<Expression>().Where(uses.Names));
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
                foreach(var (lender, _, taken) in Lenders(step))
                {
                    foreach(var used in BodyWalker.DescendantsAndSelf(lender).OfType<Expression>().Where(uses.Names))
                    {
                        uses.Used(state, uses.Named(used)!, used, taken.Ownership == OwnershipKind.Borrowed || mutating.Contains(used), local => uses.LiveAfter(graph, step, local, []),
                            local => uses.LiveAfter(graph, step, local, []));
                    }
                }

                if(step is { Kind: FlowStepKind.Evaluate, Node: Expression reference } && uses.Named(reference) is { } named && !rebound.Contains(reference))
                {
                    uses.Used(state, named, reference, mutating.Contains(reference), after: local => uses.LiveAfter(graph, step, local, []));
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
                        var written = BodyWalker.DescendantsAndSelf(target).OfType<Expression>().Where(uses.Names).ToList();
                        foreach(var (local, active) in state)
                        {
                            var reached = written.Where(reference => (active & Active) != 0 && uses.Reaches(local, uses.Named(reference)!, reference)).ToList();
                            if(reached.Count != 0)
                            {
                                _ = uses.Later.Add(local);
                                _ = uses.Overlapping.Add(local);
                                uses.Mutated(local, target);
                                reached.ForEach(reference => uses.Outlives(local, uses.Named(reference)!, candidate => uses.LiveAfter(graph, step, candidate, [])));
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

    private void Used(ImmutableDictionary<LocalVariable, int> state, LocalVariable named, Expression reference, bool mutates, Func<LocalVariable, bool>? live = null,
        Func<LocalVariable, bool>? after = null)
    {
        if((state.GetValueOrDefault(named) & HandedOff) != 0)
        {
            _ = ReadAfterHandOff.Add(named);
        }

        foreach(var (local, active) in state)
        {
            if(Reaches(local, named, reference) && !(patterned.Contains(local) && handOffs.Contains(reference)) && (live is null || live(local)))
            {
                _ = Later.Add(local);
                if((active & Active) != 0)
                {
                    _ = Overlapping.Add(local);
                    if(mutates)
                    {
                        Mutated(local, reference);
                        Outlives(local, named, after);
                    }
                }
            }
        }
    }

    private bool LiveAfter(FlowGraph graph, FlowStep step, LocalVariable local, HashSet<LocalVariable> visiting)
    {
        return visiting.Add(local) && (LaterUses.After(graph, step, local)
            || sources.Where(pair => pair.Value.Contains(local)).Any(pair => LiveAfter(graph, step, pair.Key, visiting)));
    }

    private static IEnumerable<CallArgument> Lenders(FlowStep step)
    {
        var nodes = step.Kind == FlowStepKind.Evaluate ? OwnershipFlow.ContextAnchors(step).Prepend(step.Node) : OwnershipFlow.ContextAnchors(step);
        return nodes.Distinct(ReferenceEqualityComparer.Instance).SelectMany(FlowGraphs.Shared.Reads.ArgumentsOf);
    }

    private bool Names(Expression expression)
    {
        return Named(expression) is not null;
    }

    private LocalVariable? Named(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression reference => reference.Local,
            ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false } => self,
            InvocationExpression invocation when self is not null && CallOperands.OnThis(invocation) => self,
            _ => null,
        };
    }

    /// <summary>
    /// A use reaches a local's source when it names the source's root through a field path that contains the source's place
    /// or lies inside it, so a sibling field of the same holder is no use of the lease.
    /// </summary>
    private bool Reaches(LocalVariable local, LocalVariable named, Expression reference)
    {
        if(!SourcesOf(local).Contains(named))
        {
            return false;
        }

        var path = PathOf(reference);
        return !places.TryGetValue(local, out var held) || held.Where(place => ReferenceEquals(place.Root, named))
            .DefaultIfEmpty(Place.Of(named)).Any(place => Related(place.Path, path) && Touches(reference, place.Path, path.Count));
    }

    private bool Touches(Expression reference, IReadOnlyList<Field> held, int depth)
    {
        return depth >= held.Count || !touched.TryGetValue(reference, out var fields) || fields.ContainsKey(held[depth]);
    }

    private static IEnumerable<(Expression Holder, object Setter)> Setters(object node)
    {
        IReadOnlyList<Expression> targets = node switch
        {
            AssignmentExpression assignment => [.. Deconstructions.Pairs(assignment).Select(pair => pair.Target)],
            CompoundAssignmentExpression compound => [compound.Target],
            _ => [],
        };

        foreach(var target in targets)
        {
            switch(target)
            {
                case MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null, DeclaringBlock: null } property }, Receiver: var holder }:
                    yield return (holder, property);
                    break;
                case PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null, DeclaringBlock: null } property }:
                    yield return (target, property);
                    break;
            }
        }
    }

    private List<Field> PathOf(Expression reference)
    {
        var path = reference is FieldReferenceExpression { Field: var first } ? new List<Field> { first } : [];
        for(var at = reference; accesses.TryGetValue(at, out var access); at = access.Access)
        {
            path.Add(access.Field);
        }

        return path;
    }

    private static bool Related(IReadOnlyList<Field> held, IReadOnlyList<Field> used)
    {
        var shared = Math.Min(held.Count, used.Count);
        for(var i = 0; i < shared; i++)
        {
            if(!ReferenceEquals(held[i], used[i]))
            {
                return false;
            }
        }

        return true;
    }

    private IReadOnlyCollection<LocalVariable> SourcesOf(LocalVariable local)
    {
        return sources.TryGetValue(local, out var found) ? found : [];
    }

    private void Outlives(LocalVariable local, LocalVariable lender, Func<LocalVariable, bool>? after)
    {
        if(after is not null && scrutinees.TryGetValue(local, out var tested) && tested.Contains(lender) && after(local))
        {
            _ = PatternUsedAfterLender.Add(local);
        }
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
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: not null } declaration } when sources.ContainsKey(declaration.Local)
                => state.SetItem(declaration.Local, Active),
            { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: var target }
                => Introduced(HandedOffBySplit(state, deconstruction), target),
            { Kind: FlowStepKind.Evaluate, Node: CloneExpression { PendingFrom: { } from, PendingInto: null } } when sources.ContainsKey(from)
                => state.SetItem(from, state.GetValueOrDefault(from) | HandedOff),
            { Kind: FlowStepKind.Bind, Variable: { } bound } when sources.ContainsKey(bound) => state.SetItem(bound, Active),
            { Kind: FlowStepKind.Leave, Node: var key } => state.SetItems(state.Where(pair => ReferenceEquals(homes.GetValueOrDefault(pair.Key), key))
                .Select(pair => new KeyValuePair<LocalVariable, int>(pair.Key, Left))),
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression reference } }
                => Assigned(Rebound(state, reference.Local), reference.Local),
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

    private ImmutableDictionary<LocalVariable, int> Assigned(ImmutableDictionary<LocalVariable, int> state, LocalVariable assigned)
    {
        return sources.ContainsKey(assigned) ? state.SetItem(assigned, state.GetValueOrDefault(assigned) | Active) : state;
    }

    private ImmutableDictionary<LocalVariable, int> Rebound(ImmutableDictionary<LocalVariable, int> state, LocalVariable written)
    {
        state = state.RemoveRange(state.Keys.Where(local => SourcesOf(local).Contains(written)));
        return state.TryGetValue(written, out var known) ? state.SetItem(written, known & ~HandedOff) : state;
    }
}