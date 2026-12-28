using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues : IFlowLattice<Holdings>
{
    private readonly Dictionary<LocalVariable, ImmutableHashSet<Held>> crossing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, ImmutableHashSet<object>> aliased = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, ImmutableHashSet<Held>> everHeld = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> strays = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, FlowGraph> declaredIn = new(ReferenceEqualityComparer.Instance);
    private LocalVariable? handedValue;
    private FlowGraph? outermost;
    private FlowGraph? running;
    private bool grew;

    public static bool IsSource(LocalVariable local)
    {
        return local is { IsReadonly: true, IsFailed: false, Parameter: null, IsIterationVariable: false } and not SlotCapture;
    }

    public ImmutableHashSet<Held> EverHeldBy(LocalVariable local)
    {
        return everHeld.GetValueOrDefault(local, Held.Nothing);
    }

    private void Follow(object root, object member)
    {
        var graph = flowGraphs.GraphOf(root);
        handedValue = (member as PropertyAccessor)?.ValueParameter;
        outermost = graph;
        FindWritten(graph);
        FindLoose(root, graph);
        SolveInRounds(graph);
    }

    private Body? Solve(FlowGraph graph, Holdings entry, Action<FlowSolution<Holdings>>? settle = null)
    {
        var outer = (running, frame, met, isHanded);
        (running, frame, met, isHanded) = (graph, IsOrdered ? new Reads(frame) : null, null, false);
        var solution = FlowSolution<Holdings>.Solve(graph, this, entry);
        settle?.Invoke(solution);
        var body = SolveNested(graph, solution);
        (running, frame, met, isHanded) = outer;
        return body;
    }

    private static HashSet<FlowBlock> Following(FlowBlock block)
    {
        var following = new HashSet<FlowBlock>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<FlowBlock>(block.Successors);

        while(pending.TryPop(out var next))
        {
            if(following.Add(next))
            {
                foreach(var successor in next.Successors)
                {
                    pending.Push(successor);
                }
            }
        }

        return following;
    }

    public Holdings Join(Holdings left, Holdings right)
    {
        return ReferenceEquals(left, right) || IsAwaited(right) ? left
            : IsAwaited(left) ? right
            : left.Keys.Union(right.Keys).Where(local => !IsUnchanged(left, right, local)).Aggregate(left, (joined, local) => joined.SetItem(local, HeldBy(left, local).Union(HeldBy(right, local))));
    }

    private static bool IsUnchanged(Holdings left, Holdings right, LocalVariable local)
    {
        return !IsSource(local) && left.TryGetValue(local, out var held) && right.TryGetValue(local, out var other) && ReferenceEquals(held, other);
    }

    public bool Same(Holdings left, Holdings right)
    {
        return AreSame(left, right);
    }

    private static bool AreSame(Holdings left, Holdings right)
    {
        return ReferenceEquals(left, right)
            || (left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var held) && held.SetEquals(entry.Value)));
    }

    public Holdings Transfer(Holdings state, FlowStep step)
    {
        state = IsAwaited(state) ? Awaited : RunFirst(state, step);
        state = IsAwaited(state) ? Awaited : Apply(state, step);

        return IsAwaited(state) ? Awaited : state;
    }

    private Holdings RunFirst(Holdings state, FlowStep step)
    {
        if(IsOrdered && step.Kind is FlowStepKind.Evaluate or FlowStepKind.Run && step.Node is not FunctionReferenceExpression)
        {
            state = ImpliedCalls(step.Node).Aggregate(state, RunImplied);
        }

        if(IsOrdered && step.Kind is FlowStepKind.Evaluate)
        {
            state = step.Node switch
            {
                AsyncBlockExpression block => RunAsync(state, block),
                AssignmentExpression assignment => Deconstructions.Pairs(assignment).Aggregate(state, (current, pair) => NameTarget(current, assignment, pair.Target, pair.Value)),
                LambdaExpression or FunctionReferenceExpression or LocalReferenceExpression when !followed.Contains((Expression)step.Node) => HandOn(state, FunctionsOf(state, (Expression)step.Node)),
                _ => state,
            };
        }

        return state;
    }

    private Holdings Apply(Holdings state, FlowStep step)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression local }:
                Observe(local, state);
                return state;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                var update = SourceWrite.Of(assignment);
                ObserveWithin(update.Target, state);
                var pairs = Deconstructions.Pairs(assignment).ToList();
                return Copy(state, pairs.Aggregate(state, (current, pair) => Assign(current, pair.Target, pair.Value, Of(pair.Value), update.Coalescing)), pairs, update.Coalescing);

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                var stores = SourceWrite.ExchangePairs(step.Node).ToList();
                foreach(var (target, _) in stores)
                {
                    ObserveWithin(target, state);
                }

                return Copy(state, stores.Select(store => (store.Target, store.Value, Held: Of(store.Value))).ToList()
                    .Aggregate(state, (current, store) => Assign(current, store.Target, store.Value, store.Held, mayKeep: false)), stores);

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                var write = SourceWrite.Of(compound);
                ObserveWithin(write.Target, state);
                return Copy(state, Assign(CallsAt(write.Target).Aggregate(state, StoreThrough), write.Target, write.Value,
                    compound.Operator is null ? Held.Nothing : Of(compound), mayKeep: compound.Operator is null), [(write.Target, write.Value)]);

            case { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement } when SourceBinding.Of(step.Node) is { } binding:
                Alias(binding.Local, binding.Source);
                return Set(state, binding.Local, Of(binding.Source), mayKeep: true);

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer }, Variable: { } local }:
                Declared(local);

                if(local.IsRef)
                {
                    Alias(local, initializer);
                }

                return Copy(state, Name(Set(state, local, Of(initializer), mayKeep: false), local, initializer), [(new LocalReferenceExpression(initializer.Node, local), initializer)]);

            case { Kind: FlowStepKind.Declare, Variable: SlotCapture capture }:
                Declared(capture);
                return Set(state, capture, Of(capture.Initializer), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop, Variable: { } local }:
                Declared(local);
                return Set(state, local, loop.ElementConversion is { } converted ? Of(converted) : Of(loop.Collection), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } local }:
                Declared(local);
                return Set(state, local, Element(deconstruction.Initializer, [IndexOf(deconstruction.Targets, local)]), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Node: WithBlockStatement block, Variable: { } local }:
                Declared(local);
                return Set(state, local, Of(block.Value), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Variable: { } local }:
                Declared(local);
                return state;

            case { Kind: FlowStepKind.Bind, Node: Pattern pattern, Variable: { } local }:
                Declared(local);
                return ScrutineeOf(pattern) is { } scrutinee ? Set(state, local, Element(scrutinee, step.BindingElements ?? []), mayKeep: false) : state;

            case { Kind: FlowStepKind.Evaluate, Node: Expression place } when IsOwnPlace(place):
                Find(place, state);
                return state;

            case { Kind: FlowStepKind.Evaluate, Node: Expression evaluated }:
                if(IsOrdered && evaluated is InvocationExpression)
                {
                    Enter(evaluated, state);
                }

                return RunSurely(state, RunFunctions(CallsAt(evaluated).Aggregate(RunHanded(state, evaluated), StoreThrough), evaluated), evaluated);

            default:
                return state;
        }
    }

    private Holdings Assign(Holdings state, Expression target, Expression value, ImmutableHashSet<Held> held, bool mayKeep)
    {
        if(target is LocalReferenceExpression { Local: { IsRef: false } assigned })
        {
            return Set(state, assigned, held, mayKeep);
        }

        return SetterAt(target, value) is { Member: PropertyAccessor { IsAuto: false } } setter
            ? StoreThrough(state, setter)
            : Fill(Put(state, StoragesOf(target), PlaceOf(target), held), target, held, mayKeep);
    }

    private Holdings Set(Holdings state, LocalVariable local, ImmutableHashSet<Held> held, bool mayKeep)
    {
        held = changeability.Narrowed(held, local.Type);
        Grow(everHeld, local, held);

        if(local.IsReceiver)
        {
            Grow(stored, WholeInstance, [.. held.Where(value => value.Source is not InstancePart)]);
            Link(WholeInstance, held);
        }

        if((!IsOrdered || (isUnfollowed && !isRunningOthers && !isSure)) && !ReferenceEquals(declaredIn.GetValueOrDefault(local, outermost!), running))
        {
            var known = crossing.GetValueOrDefault(local, Held.Nothing);
            var joined = known.Union(held);
            grew |= joined.Count != known.Count;
            crossing[local] = joined;
        }

        state = state.SetItem(local, mayKeep ? held.Union(HeldBy(state, local)) : held);

        return IsOrdered ? state.SetItem(SureOf(Named(local)), Held.Nothing).Remove(LeftIn(Named(local))) : state;
    }

    private void Observe(LocalReferenceExpression reference, Holdings state)
    {
        var local = reference.Local;

        if(isSure)
        {
            Read(reference, ValuesOf(state, SureBy(state, local), local.Type));
            return;
        }

        var held = HeldBy(state, local).Union(crossing.GetValueOrDefault(local, Held.Nothing));

        foreach(var referent in local.IsRef ? aliased.GetValueOrDefault(local, Nowhere) : Nowhere)
        {
            held = held.Union(referent is LocalVariable named ? HeldBy(state, named) : Instance);
        }

        Read(reference, held.Union(HeldBy(state, LeftIn(Named(local)))));
    }

    private void ObserveWithin(object target, Holdings state)
    {
        foreach(var read in BodyWalker.DescendantsAndSelf(target).OfType<Expression>())
        {
            if(read is LocalReferenceExpression reference)
            {
                Observe(reference, state);
            }
            else if(IsOwnPlace(read))
            {
                Find(read, state);
            }
        }
    }

    private ImmutableHashSet<Held> HeldBy(Holdings state, LocalVariable local)
    {
        var assigned = local is FieldSlot && sharedPlaces.Contains(local.Name) ? Held.Nothing
            : state.TryGetValue(local, out var held) ? held
            : local.IsReceiver ? [new Held(Held.This)]
            : local.Parameter is { } parameter ? [new Held(parameter)]
            : ReferenceEquals(local, handedValue) ? [new Held(local)]
            : clauses.TryGetValue(local, out var clause) ? [new Held(clause)]
            : local is FieldSlot ? [new Held(new InstancePart(local.Name))]
            : local is SureSlot { Named: var copied } ? copied is Parameter && !rewritten.Contains(copied) ? [new Held(copied)] : Held.Nothing
            : local is FunctionSlot { Named: var named } ? [new Held(named is Parameter ? named : Held.Anything)]
            : Held.Nothing;

        return IsSource(local) ? assigned.Add(new Held(local)) : assigned;
    }

    private void Declared(LocalVariable local)
    {
        declaredIn[local] = running!;
    }

    private void Alias(LocalVariable local, Expression referent)
    {
        var known = aliased.GetValueOrDefault(local, Nowhere);
        var joined = known.Union(StoragesOf(referent));
        grew |= joined.Count != known.Count || (StoragesOf(referent).Count == 0 && strays.Add(local));
        aliased[local] = joined;
    }

    private ImmutableHashSet<Held> Element(Expression value, IReadOnlyList<int> path)
    {
        return path.Count > 0 && path[0] is var index && value is TupleLiteralExpression literal && index >= 0 && index < literal.Elements.Count
            ? Element(literal.Elements[index], [.. path.Skip(1)])
            : Of(value);
    }

    private static int IndexOf(IReadOnlyList<LocalVariable> targets, LocalVariable local)
    {
        for(var i = 0; i < targets.Count; i++)
        {
            if(ReferenceEquals(targets[i], local))
            {
                return i;
            }
        }

        return -1;
    }
}