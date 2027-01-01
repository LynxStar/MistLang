using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues
{
    private readonly Dictionary<LocalVariable, ImmutableHashSet<Held>> crossing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, ImmutableHashSet<object>> aliased = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, ImmutableHashSet<Held>> everHeld = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> strays = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, FlowGraph> declaredIn = new(ReferenceEqualityComparer.Instance);
    private bool grew;

    public static bool IsSource(LocalVariable local)
    {
        return local is { IsReadonly: true, IsFailed: false, Parameter: null, IsIterationVariable: false } and not SlotCapture;
    }

    public ImmutableHashSet<Held> EverHeldBy(LocalVariable local)
    {
        return everHeld.GetValueOrDefault(local, Held.Nothing);
    }

    private (EffectSnapshot? Exit, ImmutableArray<FieldChanges> Amid) Follow(object root)
    {
        var graph = flowGraphs.GraphOf(root);
        FindWritten(graph);
        FindLoose(root, graph);
        return SolveInRounds(graph);
    }

    private Body? Solve(Evaluation scope, FlowGraph graph, Holdings entry, Action<Evaluation, FlowSolution<Holdings>>? settle = null)
    {
        scope = scope with { Graph = graph, Frame = IsOrdered ? new Reads(scope.Frame) : null, Met = null, IsHanded = false };
        var solution = FlowSolution<Holdings>.Check(graph, new Lattice(this, scope), entry);
        settle?.Invoke(scope, solution);
        return SolveNested(scope, graph, solution);
    }

    private sealed record Evaluation(FlowGraph? Outermost = null, FlowGraph? Graph = null, Reads? Frame = null, Met? Met = null, RunAt? Here = null,
        bool IsLive = true, bool IsRunningOthers = false, bool IsSure = false, bool IsUnfollowed = false, bool IsHanded = false, bool IsApart = false)
    {
        public static Evaluation Root { get; } = new();
    }

    private sealed class Lattice(HeldValues values, Evaluation scope) : IFlowLattice<Holdings>
    {
        public Holdings Join(Holdings left, Holdings right)
        {
            return values.Join(left, right);
        }

        public bool Same(Holdings left, Holdings right)
        {
            return HeldValues.Same(left, right);
        }

        public Holdings Transfer(Holdings state, FlowStep step)
        {
            return values.Transfer(scope, state, step);
        }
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

    private Holdings Join(Holdings left, Holdings right)
    {
        return ReferenceEquals(left, right) || IsAwaited(right) ? left
            : IsAwaited(left) ? right
            : left.Slots.Keys.Union(right.Slots.Keys).Where(local => !IsUnchanged(left, right, local)).Aggregate(right.IsUnsure ? MadeUnsure(left) : left, (joined, local) => joined.SetItem(local, HeldBy(left, local).Union(HeldBy(right, local))));
    }

    private static bool IsUnchanged(Holdings left, Holdings right, object local)
    {
        return !(local is LocalVariable variable && IsSource(variable)) && left.Slots.TryGetValue(local, out var held) && right.Slots.TryGetValue(local, out var other) && ReferenceEquals(held, other);
    }

    private static bool Same(Holdings left, Holdings right)
    {
        return ReferenceEquals(left, right)
            || (left.IsPending == right.IsPending && left.IsUnsure == right.IsUnsure && left.Slots.Count == right.Slots.Count
                && left.Slots.All(entry => right.Slots.TryGetValue(entry.Key, out var held) && held.SetEquals(entry.Value)));
    }

    private Holdings Transfer(Evaluation scope, Holdings state, FlowStep step)
    {
        state = IsAwaited(state) ? Awaited : RunFirst(scope, state, step);
        state = IsAwaited(state) ? Awaited : Apply(scope, state, step);

        return IsAwaited(state) ? Awaited : state;
    }

    private Holdings RunFirst(Evaluation scope, Holdings state, FlowStep step)
    {
        if(IsOrdered && step.Kind is FlowStepKind.Evaluate or FlowStepKind.Run && step.Node is not FunctionReferenceExpression)
        {
            state = ImpliedCalls(scope, step.Node).Aggregate(state, (before, target) => RunImplied(scope, before, target));
        }

        if(IsOrdered && step.Kind is FlowStepKind.Evaluate)
        {
            state = step.Node switch
            {
                AsyncBlockExpression block => RunAsync(scope, state, block),
                AssignmentExpression assignment => Deconstructions.Pairs(assignment).Aggregate(state, (current, pair) => NameTarget(scope, current, assignment, pair.Target, pair.Value)),
                LambdaExpression or FunctionReferenceExpression or LocalReferenceExpression when !followed.Contains((Expression)step.Node) => HandOn(scope, state, FunctionsOf(scope, state, (Expression)step.Node)),
                _ => state,
            };
        }

        return state;
    }

    private Holdings Apply(Evaluation scope, Holdings state, FlowStep step)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression local }:
                Observe(scope, local, state);
                return state;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                var update = SourceWrite.Of(assignment);
                ObserveWithin(scope, update.Target, state);
                var pairs = Deconstructions.Pairs(assignment).ToList();
                return Copy(scope, state, pairs.Aggregate(state, (current, pair) => Assign(scope, current, pair.Target, pair.Value, Of(scope, pair.Value), update.Coalescing)), pairs, update.Coalescing);

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                var stores = SourceWrite.ExchangePairs(step.Node).ToList();
                foreach(var (target, _) in stores)
                {
                    ObserveWithin(scope, target, state);
                }

                return Copy(scope, state, stores.Select(store => (store.Target, store.Value, Held: Of(scope, store.Value))).ToList()
                    .Aggregate(state, (current, store) => Assign(scope, current, store.Target, store.Value, store.Held, mayKeep: false)), stores);

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                var write = SourceWrite.Of(compound);
                ObserveWithin(scope, write.Target, state);
                return Copy(scope, state, Assign(scope, CallsAt(scope, write.Target).Aggregate(state, (before, called) => StoreThrough(scope, before, called)), write.Target, write.Value,
                    compound.Operator is null ? Held.Nothing : Of(scope, compound), mayKeep: compound.Operator is null), [(write.Target, write.Value)]);

            case { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement } when SourceBinding.Of(step.Node) is { } binding:
                Alias(binding.Local, binding.Source);
                return Set(scope, state, binding.Local, Of(scope, binding.Source), mayKeep: true);

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer }, Variable: { } local }:
                Declared(scope, local);

                if(local.IsRef)
                {
                    Alias(local, initializer);
                }

                return Copy(scope, state, Name(scope, Set(scope, state, local, Of(scope, initializer), mayKeep: false), local, initializer), [(new LocalReferenceExpression(initializer.Node, local), initializer)]);

            case { Kind: FlowStepKind.Declare, Variable: SlotCapture capture }:
                Declared(scope, capture);
                return Set(scope, state, capture, Of(scope, capture.Initializer), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop, Variable: { } local }:
                Declared(scope, local);
                return Set(scope, state, local, loop.ElementConversion is { } converted ? Of(scope, converted) : Of(scope, loop.Collection), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } local }:
                Declared(scope, local);
                return Set(scope, state, local, Element(scope, deconstruction.Initializer, [IndexOf(deconstruction.Targets, local)]), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Node: WithBlockStatement block, Variable: { } local }:
                Declared(scope, local);
                return Set(scope, state, local, Of(scope, block.Value), mayKeep: false);

            case { Kind: FlowStepKind.Introduce, Variable: { } local }:
                Declared(scope, local);
                return state;

            case { Kind: FlowStepKind.Bind, Node: Pattern pattern, Variable: { } local }:
                Declared(scope, local);
                return ScrutineeOf(pattern) is { } scrutinee ? Set(scope, state, local, Element(scope, scrutinee, step.BindingElements ?? []), mayKeep: false) : state;

            case { Kind: FlowStepKind.Evaluate, Node: Expression place } when IsOwnPlace(place):
                Find(scope, place, state);
                return state;

            case { Kind: FlowStepKind.Evaluate, Node: Expression evaluated }:
                if(IsOrdered && evaluated is InvocationExpression)
                {
                    Enter(scope, evaluated, state);
                }

                return RunSurely(scope, state, RunFunctions(scope, CallsAt(scope, evaluated).Aggregate(RunHanded(scope, state, evaluated), (before, called) => StoreThrough(scope, before, called)), evaluated), evaluated);

            default:
                return state;
        }
    }

    private Holdings Assign(Evaluation scope, Holdings state, Expression target, Expression value, ImmutableHashSet<Held> held, bool mayKeep)
    {
        if(target is LocalReferenceExpression { Local: { IsRef: false } assigned })
        {
            return Set(scope, state, assigned, held, mayKeep);
        }

        return SetterAt(scope, target, value) is { Member: PropertyAccessor { IsAuto: false } } setter
            ? StoreThrough(scope, state, setter)
            : Fill(Put(scope, state, StoragesOf(target), PlaceOf(target), held), target, held, mayKeep);
    }

    private Holdings Set(Evaluation scope, Holdings state, LocalVariable local, ImmutableHashSet<Held> held, bool mayKeep)
    {
        held = changeability.Narrowed(held, local.Type);
        Grow(scope, everHeld, local, held);

        if(local.IsReceiver)
        {
            Grow(scope, stored, WholeInstance, [.. held.Where(value => value.Source is not InstancePart)]);
            Link(scope, WholeInstance, held);
        }

        if((!IsOrdered || (scope.IsUnfollowed && !scope.IsRunningOthers && !scope.IsSure)) && Crosses(scope, local))
        {
            var known = crossing.GetValueOrDefault(local, Held.Nothing);
            var joined = known.Union(held);
            grew |= joined.Count != known.Count;
            crossing[local] = joined;
        }

        state = state.SetItem(local, mayKeep ? held.Union(HeldBy(state, local)) : held);

        return IsOrdered ? state.SetItem(new SureSlot(Named(local)), Held.Nothing).Remove(new LeftSlot(Named(local))) : state;
    }

    private void Observe(Evaluation scope, LocalReferenceExpression reference, Holdings state)
    {
        var local = reference.Local;

        if(scope.IsSure)
        {
            Read(scope, reference, ValuesOf(state, SureBy(state, local), local.Type));
            return;
        }

        var held = HeldBy(state, local).Union(crossing.GetValueOrDefault(local, Held.Nothing));

        foreach(var referent in local.IsRef ? aliased.GetValueOrDefault(local, Nowhere) : Nowhere)
        {
            held = held.Union(referent is LocalVariable named ? HeldBy(state, named) : Instance);
        }

        Read(scope, reference, held.Union(HeldBy(state, new LeftSlot(Named(local)))));
    }

    private void ObserveWithin(Evaluation scope, object target, Holdings state)
    {
        foreach(var read in BodyWalker.DescendantsAndSelf(target).OfType<Expression>())
        {
            if(read is LocalReferenceExpression reference)
            {
                Observe(scope, reference, state);
            }
            else if(IsOwnPlace(read))
            {
                Find(scope, read, state);
            }
        }
    }

    private ImmutableHashSet<Held> HeldBy(Holdings state, object slot)
    {
        var assigned = slot is InstancePart field && sharedPlaces.Contains(field.Place) ? Held.Nothing
            : state.Slots.TryGetValue(slot, out var held) ? held
            : slot is LocalVariable { IsReceiver: true } ? [new Held(Held.This)]
            : slot is LocalVariable { Parameter: { } parameter } ? [new Held(parameter)]
            : member is PropertyAccessor accessor && ReferenceEquals(slot, accessor.ValueParameter) ? [new Held(slot)]
            : slot is LocalVariable variable && clauses.TryGetValue(variable, out var clause) ? [new Held(clause)]
            : slot is InstancePart ? [new Held(slot)]
            : slot is SureSlot { Named: var copied } ? copied is Parameter && !rewritten.Contains(copied) ? [new Held(copied)] : Held.Nothing
            : slot is FunctionSlot { Named: var named } ? [new Held(named is Parameter ? named : Held.Anything)]
            : Held.Nothing;

        return slot is LocalVariable local && IsSource(local) ? assigned.Add(new Held(local)) : assigned;
    }

    private bool Crosses(Evaluation scope, LocalVariable local)
    {
        return !ReferenceEquals(declaredIn.TryGetValue(local, out var graph) ? graph : scope.Outermost, scope.Graph);
    }

    private void Declared(Evaluation scope, LocalVariable local)
    {
        declaredIn[local] = scope.Graph!;
    }

    private void Alias(LocalVariable local, Expression referent)
    {
        var known = aliased.GetValueOrDefault(local, Nowhere);
        var joined = known.Union(StoragesOf(referent));
        grew |= joined.Count != known.Count || (StoragesOf(referent).Count == 0 && strays.Add(local));
        aliased[local] = joined;
    }

    private ImmutableHashSet<Held> Element(Evaluation scope, Expression value, IReadOnlyList<int> path)
    {
        return path.Count > 0 && path[0] is var index && value is TupleLiteralExpression literal && index >= 0 && index < literal.Elements.Count
            ? Element(scope, literal.Elements[index], [.. path.Skip(1)])
            : Of(scope, value);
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