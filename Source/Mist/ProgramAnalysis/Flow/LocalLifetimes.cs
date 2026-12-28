using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

[Flags]
internal enum Holding
{
    Owned = 1,
    Unowned = 2,
}

/// <summary>
/// A callee owns what it is given from the moment it is entered and releases it itself if it throws,
/// so the hand-offs of a call are made before its own throw is counted. A task keeps the subtree
/// approximation its promotion reads.
/// </summary>
internal sealed partial class LocalLifetimes : IFlowLattice<Holdings>
{
    private readonly FlowGraphs flowGraphs;

    private static readonly Holdings Nothing = ImmutableDictionary.Create<object, Holding>(ReferenceEqualityComparer.Instance);

    private readonly LifetimeOwners owners;
    private readonly LifetimePlan plan;
    private readonly HashSet<object> callees;
    private readonly Dictionary<object, List<WithBlockStatement>> enclosing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ValueHandoff, List<Expression>> pending = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, (InvocationExpression? Call, ArgumentSelection? Deferred)> selected = new(ReferenceEqualityComparer.Instance);

    private LocalLifetimes(FlowGraphs flowGraphs, LifetimeOwners owners, object root, LifetimePlan plan)
    {
        this.flowGraphs = flowGraphs;
        this.owners = owners;
        this.plan = plan;
        callees = BodyWalker.DescendantsAndSelf(root)
            .OfType<InvocationExpression>()
            .Select(invocation => invocation.Receiver)
            .Where(receiver => receiver is MemberAccessExpression { Member: null or MethodGroupResult })
            .ToHashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var (scope, _) in owners.Scopes)
        {
            Enclose(scope);
        }

        foreach(var handoff in owners.Handoffs.Transfers.Where(TakesSelection))
        {
            var selection = handoff.Source.Taken(flowGraphs);
            if(!selection.IsSelection || NamesOneOwner(selection))
            {
                continue;
            }

            var leaves = selection.Leaves.ToList();
            var deferred = handoff.DeferredUntil is { } at ? new ArgumentSelection(selection.Value, at, leaves) : null;
            var inside = deferred is null ? null : BodyWalker.DescendantsAndSelf(handoff.Value).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach(var leaf in leaves.Where(leaf => deferred is null || !IsHeldThrough(leaf)))
            {
                var delayed = inside is not null && owners.OwnerOf(leaf) is (LocalVariable or Parameter or Field) and var owner
                    && !owners.HasHomeIn(owner, inside);
                if(selected.TryAdd(leaf, (handoff.Call, delayed ? deferred : null)) && delayed)
                {
                    if(!pending.TryGetValue(handoff, out var inputs))
                    {
                        pending.Add(handoff, inputs = []);
                    }

                    inputs.Add(leaf);
                }
            }
        }

        foreach(var leaf in owners.Selections)
        {
            _ = selected.TryAdd(leaf, default);
        }
    }

    public static bool IsTracked(FlowGraphs flowGraphs, IMistType type)
    {
        if(Members(type) is { Count: > 0 } payloads)
        {
            return payloads.Any(type => IsTracked(flowGraphs, type));
        }

        if(Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element)
        {
            return IsTracked(flowGraphs, element) || TaskResult.IsValueTask(element);
        }

        if(OwnedTypes.Unwrapped(type) is TypeParameter parameter)
        {
            return OwnedTypes.CanBeLinear(parameter);
        }

        return (ClassType.DisciplineArgument(OwnedTypes.Unwrapped(type)) is { } argument
                ? OwnedTypes.CanCarryLinear(argument) : PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Linear })
            && !TaskResult.IsTask(type)
            && (ReleaseCalls.Drops(flowGraphs.Clones, type, awaitable: false).Any() || (PurityJudge.DefinitionOf(type) is ConcreteType declared && flowGraphs.SynthesizesDrop(declared)));
    }

    internal static bool IsRelevant(FlowGraphs flowGraphs, IMistType type)
    {
        return IsRelevant(flowGraphs, type, type => EndsRelevant(flowGraphs, type));
    }

    internal static bool EntersRelevant(FlowGraphs flowGraphs, IMistType type)
    {
        return !IsTracked(flowGraphs, type) && (IsRelevant(flowGraphs, type) || EntersOpen(type));
    }

    /// <summary>
    /// Whether <paramref name="type"/> is a parameter declared <c>T : relevant</c>, whose release its closing decides at run
    /// time. A <c>@discipline</c> slot carries the same constraint once projected, but there the declaring container takes
    /// the value over, so a member that receives one ends nothing.
    /// </summary>
    internal static bool EntersOpen(IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? members.Any(EntersOpen)
            : type is TypeParameter { ProjectedOwnership: null } parameter
                && parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Relevant);
    }

    internal static bool IsRelevantSlot(FlowGraphs flowGraphs, IMistType type)
    {
        return !IsTracked(flowGraphs, type) && (IsRelevant(flowGraphs, type) || TaskResult.Awaits(type)
            || (Members(type) is { Count: > 0 } payloads ? payloads.Any(type => IsRelevantSlot(flowGraphs, type))
                : Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element && IsRelevantSlot(flowGraphs, element)));
    }

    internal static bool RunsKnownRelevantDrop(FlowGraphs flowGraphs, IMistType type)
    {
        return IsRelevant(flowGraphs, type, type => RunsKnownDrop(flowGraphs.Clones, type));
    }

    /// <summary>
    /// A class held as a base releases through the empty <c>Drop</c> its base has for a subclass, and one whose fields
    /// hold only optional values through its synthesized one. <see cref="ReleaseCalls.Drops(CloneDerivation, IMistType, bool)"/> names
    /// neither, because no body it could judge is known there.
    /// </summary>
    internal static bool EndsRelevant(FlowGraphs flowGraphs, IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Relevant } concrete
            && (RunsKnownDrop(flowGraphs.Clones, type) || (concrete is ClassType && flowGraphs.SynthesizesDrop(concrete)));
    }

    private static bool RunsKnownDrop(CloneDerivation clones, IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Relevant }
            && ReleaseCalls.Drops(clones, type, awaitable: false).Any();
    }

    private static bool IsRelevant(FlowGraphs flowGraphs, IMistType type, Func<IMistType, bool> ends)
    {
        return !TaskResult.Awaits(type) && !IsTracked(flowGraphs, type) && (Members(type) is { Count: > 0 } payloads
            ? payloads.Any(payload => IsRelevant(flowGraphs, payload, ends))
            : Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element ? IsRelevant(flowGraphs, element, ends)
            : (type is TypeParameter parameter && ClassType.IsSharedRelevant(parameter)) || ends(type));
    }

    public static bool IsScoped(FlowGraphs flowGraphs, IMistType type)
    {
        if(Members(type) is { Count: > 0 } payloads)
        {
            return !payloads.Any(type => IsTracked(flowGraphs, type)) && payloads.Any(type => IsScoped(flowGraphs, type));
        }

        if(Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element)
        {
            return IsScoped(flowGraphs, element);
        }

        return (ClassType.DisciplineArgument(OwnedTypes.Unwrapped(type)) is { } argument
                ? !OwnedTypes.CanCarryLinear(argument) && OwnedTypes.DisciplineOf(argument) == SubstructuralDiscipline.Affine
                : PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Affine })
            && ReleaseCalls.Drops(flowGraphs.Clones, type, awaitable: false).Any();
    }

    internal static IReadOnlyList<IMistType>? Members(IMistType type)
    {
        return ResultTransfers.Payloads(type) is { Count: > 0 } payloads ? payloads : UnionMembers.Of(type);
    }

    public static LifetimePlan Plan(FlowGraphs flowGraphs,
        object root, Method? method = null, ConcreteType? holder = null, FlowGraph? graph = null, LocalTiers? tiers = null, object? member = null,
        bool handsOn = false, LifetimeExits? exits = null, BodyHandoffs? handoffs = null, BackingStorage? backing = null)
    {
        var entering = method is Constructor constructor && ReferenceEquals(constructor.Body, root) ? ChainLifetimes.Of(flowGraphs, constructor)?.AtBody : null;
        return Solved(flowGraphs, root, method, holder, graph, tiers, member, handsOn, entering: entering, exits: exits, handoffs: handoffs, backing: backing).Plan;
    }

    internal static (LifetimePlan Plan, Holdings Exit) Solved(FlowGraphs flowGraphs,
        object root, Method? method, ConcreteType? holder = null, FlowGraph? graph = null, LocalTiers? tiers = null, object? member = null,
        bool handsOn = false, bool lends = false, Holdings? entering = null, LifetimeExits? exits = null, BodyHandoffs? handoffs = null, BackingStorage? backing = null)
    {
        var held = tiers ?? flowGraphs.Tiers;
        var owners = LifetimeOwners.Of(flowGraphs, root, method, holder, held, arm => (graph ??= flowGraphs.GraphOf(root)).GuardCanFail(arm), member as Indexer, handoffs);

        if(handsOn && root is Expression handed)
        {
            owners.HandOn(handed, lends);
        }

        var plan = new LifetimePlan(flowGraphs, owners.Declarations)
        {
            Exits = exits,
            Tiers = held,
            RefScopes = RefLocalScopes.Of(flowGraphs.Emitted, root, flowGraphs.Compounds),
            StoredSlots = new(() => RefLocalScopes.StoredSlots(flowGraphs.Emitted, root, flowGraphs.Compounds)),
        };
        var ownership = flowGraphs.Check();
        var exit = Nothing;

        var needsFlow = owners.Count > 0;
        var storage = backing is not null && ValueEndings.OwesRelease(backing.ClosedType) ? backing : null;
        var choices = new List<SwitchExpression>();
        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            plan.DiscardAt(flowGraphs, node);
            plan.RepeatAt(flowGraphs, node);
            if(node is AssignmentExpression assignment)
            {
                needsFlow = needsFlow || ReplacementLifetimes.Applies(flowGraphs, assignment);
                if(storage is not null)
                {
                    foreach(var handoff in owners.Handoffs.At(assignment))
                    {
                        PlanBackingWrite(plan, storage, handoff);
                    }
                }
            }

            if(node is SwitchExpression choice)
            {
                choices.Add(choice);
                if(owners.Bindings.HoldsScrutinee(choice))
                {
                    plan.HoldSwitch(choice);
                }

                plan.HoldLeaves(choice, owners.Bindings.HeldLeaves(choice));

                if(ownership?.SwitchFieldOwner(choice) is { } owner)
                {
                    plan.HoldSwitchFieldOwner(choice, owner);
                }
            }
        }

        owners.Handoffs.LendYieldedLeaves(flowGraphs, choices, plan);
        foreach(var (argument, owed, mayHandOn) in PassedTasks.PassedIn(flowGraphs, BodyWalker.DescendantsAndSelf(root)))
        {
            if(PassedTasks.IsStarted(argument))
            {
                plan.HoldTask(argument, owed);
            }

            foreach(var owner in mayHandOn ? TaskHolders.NamedBy(argument) : [])
            {
                plan.HandOn(owner);
            }
        }

        if(root is Expression body && EndedValues.DiscardedRoot(member, body) is { } discarded)
        {
            plan.DiscardValue(flowGraphs, discarded, scopeless: true);
        }

        foreach(var handoff in owners.Patterns)
        {
            plan.Bind(handoff);
        }

        if(needsFlow)
        {
            var lifetimes = new LocalLifetimes(flowGraphs, owners, root, plan);
            var entry = Nothing;
            foreach(var (stored, task) in owners.Tasks)
            {
                plan.HoldTask(stored, task);
            }

            foreach(var owner in owners.Entered)
            {
                plan.Enter(owner, owners.Tasks.ContainsKey(owner) ? TaskHolders.EntryOf(((Parameter)owner).Type) : entering?.GetValueOrDefault(owner, Holding.Owned) ?? Holding.Owned);
                entry = entry.SetItem(owner, plan.EntryOf(owner));
            }

            foreach(var field in owners.ConstructionFields)
            {
                entry = entry.SetItem(field, field.Initializer is not null || method is Constructor { ChainKind: ConstructorChainKind.This }
                    ? Holding.Owned : Holding.Unowned);
            }

            graph ??= flowGraphs.GraphOf(root);
            PlanConstruction(flowGraphs, root, graph, plan);
            exit = lifetimes.Solve(graph, plan, entry);
            plan.Settle();
        }

        return (plan, exit);
    }

    public Holdings Join(Holdings left, Holdings right)
    {
        var joined = left;

        foreach(var (owner, holding) in right)
        {
            joined = joined.SetItem(owner, joined.TryGetValue(owner, out var other) ? other | holding : holding);
        }

        return joined;
    }

    public bool Same(Holdings left, Holdings right)
    {
        return left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var holding) && holding == pair.Value);
    }

    public Holdings Transfer(Holdings state, FlowStep step)
    {
        foreach(var side in Swapped(state, step))
        {
            state = state.SetItem(side.Owner, side.Holding);
        }

        foreach(var change in Changes(state, step))
        {
            var next = change.Owned ? Holding.Owned : Holding.Unowned;
            if(change.Deferred is not null)
            {
                next |= state[change.Owner];
            }

            state = state.SetItem(change.Owner, next);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && owners.Owns(expression))
        {
            state = state.SetItem(expression, Holding.Owned);
        }

        if(plan.Handoff(step) is { } handoff)
        {
            var held = state.GetValueOrDefault(handoff.Holder, Holding.Owned);
            return state.SetItem(handoff.Holder, Holding.Unowned).SetItem(handoff.Site.Binding, held);
        }

        if(step is { Kind: FlowStepKind.End, Node: SwitchArm skipped, Holds: false }
            && plan.Taken(skipped) is { Site.ResumesOnFailure: true } resumed
            && state.TryGetValue(resumed.Site.Binding, out var remaining))
        {
            state = state.SetItem(resumed.Holder, state.GetValueOrDefault(resumed.Holder) | remaining);
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration } when owners.Owns(declaration.Local):
                state = state.SetItem(declaration.Local, declaration.Initializer is null && !(owners.IsAliasable(declaration.Local) && TaskHolders.HoldsFromDeclaration(declaration.Local))
                    ? Holding.Unowned : Holding.Owned);
                break;

            case { Kind: FlowStepKind.Introduce, Variable: { } variable } when owners.Introduced(variable) is { } introduced:
                state = state.SetItem(introduced, introduced is Parameter entered && owners.Tasks.ContainsKey(introduced) ? TaskHolders.EntryOf(entered.Type) : Holding.Owned);
                break;

            case { Kind: FlowStepKind.Leave or FlowStepKind.End, Node: var scope }:
                if(owners.ScopeEndingAt(scope) is { Owner: var released } && state.ContainsKey(released))
                {
                    state = state.SetItem(released, Holding.Unowned);
                }

                break;
        }

        return EndsAt(step) is { } ending ? state.RemoveRange(state.Keys.Where(owner => owners.IsHome(owner, ending))) : state;
    }

    private object? EndsAt(FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Leave or FlowStepKind.End } => step.Node,
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement }
                or { Kind: FlowStepKind.Evaluate, Node: ReturnStatement }
                or { Kind: FlowStepKind.Run, Node: WithBlockStatement } => owners.HomesAt(step.Node) ? step.Node : null,
            { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement { Targets: [.., var last] } }
                when ReferenceEquals(step.Variable, last) && owners.HomesAt(step.Node) => step.Node,
            _ => null,
        };
    }

    private Holdings Solve(FlowGraph graph, LifetimePlan plan, Holdings entry)
    {
        foreach(var owner in owners.All)
        {
            plan.Cover(owner, !owners.IsConstructionField(owner) && LifetimeOwners.AutomaticallyDrops(flowGraphs, owner));
            if(owner is LocalVariable target && owners.ElementOf(target) is { } element && IsRelevant(flowGraphs, target.Type))
            {
                plan.MarkTupleSelection(flowGraphs, target, element);
            }
        }

        foreach(var followed in owners.Aliasable)
        {
            plan.Follow(followed);
        }

        foreach(var held in owners.HeldOperands)
        {
            plan.HoldOperand(held);
        }

        return Settle(graph, plan, entry);
    }

    private static InvocationExpression? CallOf(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate ? step.Node as InvocationExpression : null;
    }

    private Holdings Settle(FlowGraph graph, LifetimePlan plan, Holdings entry)
    {
        var solution = FlowSolution<Holdings>.Solve(graph, this, entry);
        solution.Replay((state, step) => Record(state, step, plan));

        // A local function may take the receiver of the member around it, whose release then reads the same flag.
        var inner = owners.Receiver is { } receiver ? Nothing.SetItem(receiver, Holding.Owned) : Nothing;
        foreach(var slot in entry.Keys.Where(owner => owner is Field or Property && owners.IsAliasable(owner)))
        {
            var handed = entry[slot];
            solution.Replay((state, _) => handed |= state.GetValueOrDefault(slot));
            inner = inner.SetItem(slot, handed);
        }

        foreach(var nested in graph.Nested.Values)
        {
            _ = Settle(nested, plan, inner);
        }

        return solution.ReachesExit ? solution.AtExit : Nothing;
    }

    private void Record(Holdings state, FlowStep step, LifetimePlan plan)
    {
        if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } && ReplacementLifetimes.Applies(flowGraphs, assignment))
        {
            var write = SourceWrite.Of(assignment);
            var target = ReplacementLifetimes.UsesConstructionState(flowGraphs, write.Target) ? null : owners.TargetOf(write.Target);
            var holding = plan.ConstructionBefore(assignment) is ConstructionFact.Empty ? Holding.Unowned
                : target is Field && owners.IsAliasable(target) && state.TryGetValue(target, out var slot) ? slot
                : ReplacementLifetimes.UsesLocationConstruction(flowGraphs, write.Target) ? Holding.Owned
                : target is not null ? state.GetValueOrDefault(target, Holding.Unowned) : Holding.Owned;
            var source = Operands.Unwrapped(write.Value);
            var returnedField = (SourcePlace.Of(write.Target).Field is not null
                    || ReplacementLifetimes.ConstructorStorage(flowGraphs, write.Target) is not null)
                && ((source is InvocationExpression resize && BorrowedElements.IsRelocation(resize.Method))
                    || (source is LocalReferenceExpression { Local: { Parameter: null } alias } && plan.Tiers.Of(alias) == Holder.Borrowed
                        && OwnedTypes.IsReferenceStorage(write.Target.Type) && OwnedTypes.IsOwnedValue(write.Target.Type, flowGraphs.Clones)));
            if(!returnedField)
            {
                new StoreTransfer(assignment, target, Source(write.Value, state)).Replace(plan, holding);
            }
        }

        if(step.Node is SwapExpression swap && Swapped(state, step) is { Count: > 0 } swapped)
        {
            RecordSwap(swap, swapped, state, plan);
        }

        var ending = EndsAt(step);
        var atExit = state;
        Holdings? gated = null;
        foreach(var (owner, owned, at, atArgument, deferred) in Changes(state, step))
        {
            var call = (deferred is not null || ReferenceEquals(at, step.Node)) && selected.TryGetValue(at, out var selection) ? selection.Call : CallOf(step);
            var entry = call is null ? CallEntry.Certain : CallEntries.Of(call, receiver => owners.OwnerOf(receiver) is not null);
            var passed = !owned && entry is not CallEntry.Certain && !(call?.Receiver is MemberAccessExpression { Receiver: var receiver } && ReferenceEquals(receiver, at));
            var gate = passed && entry is CallEntry.Absentable ? call : null;
            if(deferred is not null)
            {
                plan.DeferSelection(deferred, at, owner, gate);
                foreach(var scope in Enclosing(at))
                {
                    if(owners.ScopeEndingAt(scope.Body) is { Owner: var released } && ReferenceEquals(released, owner))
                    {
                        plan.Scope(scope, owner, Holding.Owned);
                    }
                }
            }
            else
            {
                plan.Mark(at, owner, owned, gate, atArgument);
            }

            if(passed && state.TryGetValue(owner, out var holding) && holding.HasFlag(Holding.Owned))
            {
                plan.Owe(owner);
            }

            if(plan.Exits is not null && gate is not null && state.TryGetValue(owner, out var prior))
            {
                gated = (gated ?? Nothing).SetItem(owner, prior);
            }

            if(ending is not null || (plan.Exits is not null && step.Node is ReturnStatement))
            {
                atExit = atExit.SetItem(owner, owned ? Holding.Owned : Holding.Unowned);
            }
        }

        if(ending is not null || step.Node is ReturnStatement or BreakStatement)
        {
            plan.Exits?.Leave(step.Node, atExit);
        }

        if(ending is not null)
        {
            if(owners.ScopeEndingAt(ending) is var (scope, released) && atExit.TryGetValue(released, out var held))
            {
                plan.Scope(scope, released, held);
            }

            foreach(var (owner, holding) in atExit)
            {
                if(owners.IsHome(owner, ending) && holding.HasFlag(Holding.Owned))
                {
                    plan.Owe(owner);
                }
            }
        }

        if(MayThrow(step))
        {
            var after = Transfer(state, step);
            plan.Exits?.Fail(step.Node, after, gated);
            var leaves = step.Node is not Expression evaluated || !StatementExits.OnlyCombines(evaluated);

            foreach(var (owner, holding) in after)
            {
                if(holding.HasFlag(Holding.Owned) && (!owners.IsAliasable(owner) || owner is Field or Property))
                {
                    plan.Owe(owner, leaves);
                }
            }

            foreach(var scope in Enclosing(step.Node))
            {
                if(owners.ScopeEndingAt(scope.Body) is { Owner: var released } && after.TryGetValue(released, out var held))
                {
                    plan.Scope(scope, released, held);
                }
            }
        }
    }

    /// <summary>
    /// A throw exits with scopes under the same ownership rules as other exits: finally releases what
    /// their holders still own. Lambda bodies throw when called, so they are outside the written scope.
    /// </summary>
    private void Enclose(WithBlockStatement scope)
    {
        var pending = new Stack<object>();
        pending.Push(scope.Body);

        while(pending.Count > 0)
        {
            var node = pending.Pop();

            if(!enclosing.TryGetValue(node, out var scopes))
            {
                scopes = [];
                enclosing.Add(node, scopes);
            }

            scopes.Add(scope);

            if(node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }
    }

    private List<WithBlockStatement> Enclosing(object node)
    {
        return enclosing.GetValueOrDefault(node) ?? [];
    }
}