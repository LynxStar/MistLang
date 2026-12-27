using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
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
    private static readonly Holdings Nothing = ImmutableDictionary.Create<object, Holding>(ReferenceEqualityComparer.Instance);

    private readonly LifetimeOwners owners;
    private readonly LifetimePlan plan;
    private readonly HashSet<object> callees;
    private readonly Dictionary<object, List<WithBlockStatement>> enclosing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, (InvocationExpression? Call, ArgumentSelection? Deferred)> selected = new(ReferenceEqualityComparer.Instance);

    private LocalLifetimes(LifetimeOwners owners, object root, LifetimePlan plan)
    {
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

        foreach(var (taken, call, settlesAt) in BodyWalker.DescendantsAndSelf(root).SelectMany(Taken))
        {
            if(Peeled(taken) is var selection && selection is SwitchExpression or CoalesceExpression && !NamesOneOwner(selection))
            {
                var leaves = Operands.Selected(selection).ToList();
                var deferred = settlesAt is null ? null : new ArgumentSelection(settlesAt, leaves);
                var inside = deferred is null ? null : BodyWalker.DescendantsAndSelf(taken).ToHashSet(ReferenceEqualityComparer.Instance);
                foreach(var leaf in leaves.Where(leaf => settlesAt is null || !IsHeldThrough(leaf)))
                {
                    var delayed = inside is not null && owners.OwnerOf(leaf) is (LocalVariable or Parameter or Field) and var owner
                        && !owners.HasHomeIn(owner, inside);
                    _ = selected.TryAdd(leaf, (call, delayed ? deferred : null));
                }
            }
        }

        foreach(var leaf in owners.Selections)
        {
            _ = selected.TryAdd(leaf, default);
        }
    }

    public static bool IsTracked(IMistType type)
    {
        if(Members(type) is { Count: > 0 } payloads)
        {
            return payloads.Any(IsTracked);
        }

        if(Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element)
        {
            return IsTracked(element) || TaskResult.IsValueTask(element);
        }

        if(OwnedTypes.Unwrapped(type) is TypeParameter parameter)
        {
            return OwnedTypes.CanBeLinear(parameter);
        }

        return (ClassType.DisciplineArgument(OwnedTypes.Unwrapped(type)) is { } argument
                ? OwnedTypes.CanCarryLinear(argument) : PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Linear })
            && !TaskResult.IsTask(type)
            && (PurityJudge.Drops(type, awaitable: false).Any() || (PurityJudge.DefinitionOf(type) is ConcreteType declared && FlowGraphs.Shared.SynthesizesDrop(declared)));
    }

    internal static bool IsRelevant(IMistType type)
    {
        return IsRelevant(type, EndsRelevant);
    }

    internal static bool EntersRelevant(IMistType type)
    {
        return !IsTracked(type) && (IsRelevant(type) || EntersOpen(type));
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

    internal static bool IsRelevantSlot(IMistType type)
    {
        return !IsTracked(type) && (IsRelevant(type) || TaskResult.Awaits(type)
            || (Members(type) is { Count: > 0 } payloads ? payloads.Any(IsRelevantSlot)
                : Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element && IsRelevantSlot(element)));
    }

    internal static bool RunsKnownRelevantDrop(IMistType type)
    {
        return IsRelevant(type, RunsKnownDrop);
    }

    /// <summary>
    /// A class held as a base releases through the empty <c>Drop</c> its base has for a subclass, and one whose fields
    /// hold only optional values through its synthesized one. <see cref="PurityJudge.Drops(IMistType, bool)"/> names
    /// neither, because no body it could judge is known there.
    /// </summary>
    internal static bool EndsRelevant(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Relevant } concrete
            && (RunsKnownDrop(type) || (concrete is ClassType && FlowGraphs.Shared.SynthesizesDrop(concrete)));
    }

    private static bool RunsKnownDrop(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Relevant }
            && PurityJudge.Drops(type, awaitable: false).Any();
    }

    private static bool IsRelevant(IMistType type, Func<IMistType, bool> ends)
    {
        return !TaskResult.Awaits(type) && !IsTracked(type) && (Members(type) is { Count: > 0 } payloads
            ? payloads.Any(payload => IsRelevant(payload, ends))
            : Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element ? IsRelevant(element, ends)
            : (type is TypeParameter parameter && ClassType.IsSharedRelevant(parameter)) || ends(type));
    }

    public static bool IsScoped(IMistType type)
    {
        if(Members(type) is { Count: > 0 } payloads)
        {
            return !payloads.Any(IsTracked) && payloads.Any(IsScoped);
        }

        if(Indexability.ArrayElement(OwnedTypes.Unwrapped(type)) is { } element)
        {
            return IsScoped(element);
        }

        return (ClassType.DisciplineArgument(OwnedTypes.Unwrapped(type)) is { } argument
                ? !OwnedTypes.CanCarryLinear(argument) && OwnedTypes.DisciplineOf(argument) == SubstructuralDiscipline.Affine
                : PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Affine })
            && PurityJudge.Drops(type, awaitable: false).Any();
    }

    internal static IReadOnlyList<IMistType>? Members(IMistType type)
    {
        return ResultTransfers.Payloads(type) is { Count: > 0 } payloads ? payloads : UnionMembers.Of(type);
    }

    public static LifetimePlan Plan(
        object root, Method? method = null, ConcreteType? holder = null, FlowGraph? graph = null, LocalTiers? tiers = null, object? member = null,
        bool handsOn = false, LifetimeExits? exits = null)
    {
        var entering = method is Constructor constructor && ReferenceEquals(constructor.Body, root) ? ChainLifetimes.Of(constructor)?.AtBody : null;
        return Solved(root, method, holder, graph, tiers, member, handsOn, entering: entering, exits: exits).Plan;
    }

    internal static (LifetimePlan Plan, Holdings Exit) Solved(
        object root, Method? method, ConcreteType? holder = null, FlowGraph? graph = null, LocalTiers? tiers = null, object? member = null,
        bool handsOn = false, bool lends = false, Holdings? entering = null, LifetimeExits? exits = null)
    {
        var held = tiers ?? LocalTiers.Current;
        var owners = LifetimeOwners.Of(root, method, holder, held, arm => (graph ??= FlowGraphs.Shared.GraphOf(root)).GuardCanFail(arm), member as Indexer);

        if(handsOn && root is Expression handed)
        {
            owners.HandOn(handed, lends);
        }

        var plan = new LifetimePlan(owners.Declarations) { Exits = exits, Tiers = held, RefScopes = RefLocalScopes.Of(root), StoredSlots = new(() => RefLocalScopes.StoredSlots(root)) };
        var ownership = FlowGraphs.Shared.Check();
        var exit = Nothing;

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            plan.DiscardAt(node);
            plan.RepeatAt(node);
            if(node is SwitchExpression choice)
            {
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

        LendYieldedLeaves(root, plan);
        foreach(var (argument, owed, mayHandOn) in PassedTasks.PassedIn(BodyWalker.DescendantsAndSelf(root)))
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
            plan.DiscardValue(discarded, scopeless: true);
        }

        foreach(var handoff in owners.Patterns)
        {
            plan.Bind(handoff);
        }

        if(owners.Count > 0 || BodyWalker.DescendantsAndSelf(root).OfType<AssignmentExpression>().Any(ReplacementLifetimes.Applies))
        {
            var lifetimes = new LocalLifetimes(owners, root, plan);
            var entry = Nothing;
            foreach(var (stored, task) in owners.Tasks)
            {
                plan.HoldTask(stored, task);
            }

            foreach(var owner in owners.Entered)
            {
                plan.Enter(owner, owners.Tasks.ContainsKey(owner) ? TaskHolders.EntryOf((Parameter)owner) : entering?.GetValueOrDefault(owner, Holding.Owned) ?? Holding.Owned);
                entry = entry.SetItem(owner, plan.EntryOf(owner));
            }

            foreach(var field in owners.ConstructionFields)
            {
                entry = entry.SetItem(field, field.Initializer is not null || method is Constructor { ChainKind: ConstructorChainKind.This }
                    ? Holding.Owned : Holding.Unowned);
            }

            graph ??= FlowGraphs.Shared.GraphOf(root);
            PlanConstruction(root, graph, plan);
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
            state = state.SetItem(change.Owner, change.Owned ? Holding.Owned : Holding.Unowned);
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
                state = state.SetItem(introduced, introduced is Parameter entered && owners.Tasks.ContainsKey(introduced) ? TaskHolders.EntryOf(entered) : Holding.Owned);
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
            plan.Cover(owner, !owners.IsConstructionField(owner) && LifetimeOwners.AutomaticallyDrops(owner));
            if(owner is LocalVariable target && owners.ElementOf(target) is { } element && IsRelevant(target.Type))
            {
                plan.MarkTupleSelection(target, element);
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
        if(step is { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } && ReplacementLifetimes.Applies(assignment))
        {
            var target = ReplacementLifetimes.UsesConstructionState(assignment.Target) ? null : owners.TargetOf(assignment.Target);
            var holding = plan.ConstructionBefore(assignment) is ConstructionFact.Empty ? Holding.Unowned
                : target is Field && owners.IsAliasable(target) && state.TryGetValue(target, out var slot) ? slot
                : ReplacementLifetimes.UsesLocationConstruction(assignment.Target) ? Holding.Owned
                : target is not null ? state.GetValueOrDefault(target, Holding.Unowned) : Holding.Owned;
            var source = Operands.Unwrapped(assignment.Value);
            var returnedField = (assignment.Target is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
                    || ReplacementLifetimes.ConstructorStorage(assignment.Target) is not null)
                && ((source is InvocationExpression resize && BorrowedElements.IsRelocation(resize.Method))
                    || (source is LocalReferenceExpression { Local: { Parameter: null } alias } && plan.Tiers.Of(alias) == Holder.Borrowed
                        && OwnedTypes.IsReferenceStorage(assignment.Target.Type) && OwnedTypes.IsOwnedValue(assignment.Target.Type, FlowGraphs.Shared.Clones)));
            if(!returnedField && (target is null || !ReferenceEquals(Source(assignment.Value, state), target)))
            {
                plan.Replace(assignment, target, holding);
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
            var call = ReferenceEquals(at, step.Node) && selected.TryGetValue(at, out var selection) ? selection.Call : CallOf(step);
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

    private readonly record struct Change(object Owner, bool Owned, Expression At, bool AtArgument = false, ArgumentSelection? Deferred = null);

    private IEnumerable<Change> Changes(Holdings state, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && owners.Owns(expression)
            && ResultTransfers.Source(expression) is { } input && Source(input, state) is { } previous)
        {
            yield return new(previous, false, expression);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression leaf } && selected.TryGetValue(leaf, out var selection) && Chosen(leaf, state) is { } chosen)
        {
            yield return new(chosen, false, leaf, Deferred: selection.Deferred);
        }

        foreach(var change in step.Kind == FlowStepKind.Evaluate ? AliasableChanges(step.Node, state) : [])
        {
            yield return change;
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: Expression installed }
                when owners.InstalledFrom(installed) is { } holder && state.ContainsKey(holder):
                yield return new(holder, false, installed);
                break;

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer } declaration }
                when owners.Owns(declaration.Local) && Source(initializer, state) is { } source:
                yield return new(source, false, initializer);
                break;

            case { Kind: FlowStepKind.Introduce, Variable: { } introduced }
                when owners.ElementOf(introduced) is { } element:
                var siblings = step.Node is TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } ? tuple.Elements : [element];
                foreach(var handed in HandedOn(siblings, siblings.TakeWhile(sibling => !ReferenceEquals(sibling, element)).Count(), state, tuple: true))
                {
                    yield return handed;
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                if(owners.TargetOf(assignment.Target) is { } target && state.ContainsKey(target))
                {
                    if(Source(assignment.Value, state) is { } moved && !ReferenceEquals(moved, target))
                    {
                        yield return new(moved, false, assignment.Value);
                    }

                    yield return new(target, true, assignment);
                }
                else if(Keeps(assignment.Target, assignment.Value) && Source(assignment.Value, state) is { } stored)
                {
                    yield return new(stored, false, assignment.Value);
                }

                foreach(var held in IndexHandoffs.OperandsOf(assignment) is { Count: > 0 } indexed ? HeldOperands.At(indexed, 0).Where(state.ContainsKey) : [])
                {
                    yield return new(held, false, assignment.Value);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                when owners.TargetOf(compound.Target) is { } updated && state.ContainsKey(updated):
                yield return new(updated, true, compound);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } returned } } when Source(returned, state) is { } source:
                yield return new(source, false, returned);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression invocation }:
                foreach(var passed in Passed(invocation.Arguments, invocation.Parameters, state))
                {
                    yield return passed;
                }

                foreach(var held in OwnedReceivers.OperandsOf(invocation) is var called && called.Count > invocation.Arguments.Count
                    ? HeldOperands.At(called, 0).Where(state.ContainsKey) : [])
                {
                    yield return new(held, false, called[Settled(called, 0)], AtArgument: true);
                }

                if(invocation is { Method.Name: "Drop", Receiver: MemberAccessExpression { Receiver: var receiver } }
                    && Source(receiver, state) is { } dropped)
                {
                    yield return new(dropped, false, receiver);
                }
                else if(OwnedReceivers.Takes(invocation) && ReceiverOf(invocation, state) is { } taken)
                {
                    var operands = OwnedReceivers.OperandsOf(invocation);
                    var handed = operands.Count - invocation.Arguments.Count - 1;
                    var settled = Settled(operands, handed);
                    yield return settled > handed
                        ? new(taken, false, operands[settled], AtArgument: true)
                        : new(taken, false, Operands.ReceiverOf(invocation) ?? invocation.Receiver);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReplaceExpression replace } when BorrowedElements.SelectLease(replace.Slot.Type, replace.Value) is null && Source(replace.Value, state) is { } replaced:
                yield return new(replaced, false, replace.Value);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ArrayLiteralExpression literal }:
                for(var i = 0; i < literal.Elements.Count; i++)
                {
                    foreach(var stored in BorrowedElements.SelectLease(literal.ElementType, literal.Elements[i]) is null ? HandedOn(literal.Elements, i, state) : [])
                    {
                        yield return stored;
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: NewExpression creation }:
                foreach(var passed in Passed(creation.Arguments, creation.Constructor?.ParametersList, state, InitializerExits.FollowArguments(creation)))
                {
                    yield return passed;
                }

                foreach(var entry in creation.Initializer.Where(Stores))
                {
                    foreach(var stored in HandedOn([entry.Value], 0, state, InitializerExits.Follow(creation, entry)))
                    {
                        yield return stored;
                    }
                }

                break;
        }
    }

    private IEnumerable<Change> AliasableChanges(object node, Holdings state)
    {
        foreach(var (operands, index) in node is IndexExpression access && plan.IsRepeated(access) ? [] : RelevantHandoffs.Of(node))
        {
            if((owners.AliasableAt(operands[index]) ?? owners.LambdaParameterAt(operands[index])) is { } handed && state.ContainsKey(handed)
                && !(handed is Field or Property && RelevantHandoffs.PassesArgument(node, operands)))
            {
                var settled = Settled(operands, index);
                yield return new(handed, false, operands[settled],
                    AtArgument: (settled != index && node is not AssignmentExpression) || (node is NewExpression creation && InitializerExits.FollowArguments(creation)));
            }
        }

        var written = node switch
        {
            AssignmentExpression { IsCoalescing: false } assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            ReplaceExpression replace when owners.AliasableAt(replace.Slot) is LocalVariable => replace.Slot,
            ReplaceExpression { IsTake: false } replace when owners.AliasableAt(replace.Slot) is Field or Property => replace.Slot,
            _ => null,
        };
        if(written is not null && owners.AliasableAt(written) is { } renewed && state.TryGetValue(renewed, out var before)
            && !(before is Holding.Owned && owners.Tasks.ContainsKey(renewed)))
        {
            yield return new(renewed, true, (Expression)node);
        }
    }

    private static bool Keeps(Expression target, Expression value)
    {
        if(target is IndexExpression retained && BorrowedElements.In(retained.Receiver.Type))
        {
            return BorrowedElements.OtherAlternative(retained.Type, value) is { } stored && OwnedTypes.IsOwnedValue(stored, FlowGraphs.Shared.Clones);
        }

        return OwnedSlots.OwnedSlot(target) is not null || target switch
        {
            IndexExpression { Indexer: null } index => OwnedTypes.OwnedArrayElement(index.Receiver.Type, FlowGraphs.Shared.Clones) is not null,
            PropertyReferenceExpression { Property.IsProjectedStorage: true }
                or MemberAccessExpression { Member: PropertyResult { Property.IsProjectedStorage: true } } => IsTracked(target.Type),
            FieldReferenceExpression { Field: var field } => Keeps(field),
            MemberAccessExpression { Member: FieldResult { Field: var field } } => Keeps(field),
            _ => false,
        };
    }

    internal static bool Stores(ObjectInitializerAssignment entry)
    {
        return entry.Member switch
        {
            FieldResult { Field: var field } => Keeps(field) || (!field.Modifiers.IsStatic && IsRelevant(field.Type)),
            PropertyResult { Property.Modifiers.IsStatic: false } => entry.TargetType is { } target && IsRelevant(target),
            _ => false,
        };
    }

    private static bool Keeps(Field field)
    {
        return !field.Modifiers.IsStatic && (OwnedProvenance.IsOwned(field) || IsTracked(field.Type));
    }

    private IEnumerable<Change> Passed(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Holdings state, bool exitFollows = false)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            foreach(var passed in Hands(arguments, parameters, i) ? HandedOn(arguments, i, state, exitFollows) : [])
            {
                yield return passed;
            }
        }
    }

    private IEnumerable<Change> HandedOn(IReadOnlyList<Expression> operands, int index, Holdings state, bool exitFollows = false, bool tuple = false)
    {
        var settled = Settled(operands, index);
        var held = HeldOperands.At(operands, index, exitFollows, tuple).Where(state.ContainsKey);
        return (Source(operands[index], state) is { } source ? held.Append(source) : held).Distinct(ReferenceEqualityComparer.Instance)
            .Select(owner => new Change(owner!, false, operands[settled], AtArgument: exitFollows || settled != index));
    }

    internal static bool Hands(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, int i)
    {
        return !Lends(parameters, i)
            && (!IsScoped(arguments[i].Type) || (parameters is not null && i < parameters.Count && parameters[i].Modifier.Ownership == OwnershipKind.Owned));
    }

    private readonly record struct TakenValue(Expression Value, InvocationExpression? Call = null, Expression? SettlesAt = null);

    private IEnumerable<TakenValue> Taken(object node)
    {
        return node switch
        {
            LocalDeclarationStatement { Initializer: { } initializer } declaration when owners.Owns(declaration.Local) => [new(initializer)],
            ReturnStatement { Value: { } returned } => [new(returned)],
            ReplaceExpression { IsTake: false } replace when BorrowedElements.SelectLease(replace.Slot.Type, replace.Value) is null => [new(replace.Value)],
            AssignmentExpression assignment when owners.TargetOf(assignment.Target) is not null || Keeps(assignment.Target, assignment.Value) => [new(assignment.Value)],
            ArrayLiteralExpression literal => literal.Elements.Where(value => BorrowedElements.SelectLease(literal.ElementType, value) is null).Select(value => new TakenValue(value)),
            TupleDeconstructionStatement deconstruction => deconstruction.Targets.Where(target => !IsRelevant(target.Type))
                .Select(owners.ElementOf).OfType<Expression>().Select(element => new TakenValue(element)),
            InvocationExpression { Method.Name: "Drop", Receiver: MemberAccessExpression { Receiver: var dropped } } => [new(dropped)],
            InvocationExpression invocation => TakenReceiver(invocation).Concat(TakenArguments(invocation.Arguments, invocation.Parameters, invocation)),
            NewExpression creation => TakenArguments(creation.Arguments, creation.Constructor?.ParametersList, null, InitializerExits.FollowArguments(creation))
                .Concat(creation.Initializer.Where(Stores)
                    .Select(entry => new TakenValue(entry.Value, SettlesAt: InitializerExits.Follow(creation, entry) ? entry.Value : null))),
            _ => [],
        };
    }

    private static IEnumerable<TakenValue> TakenReceiver(InvocationExpression call)
    {
        if(OwnedReceivers.OperandsOf(call) is var operands && operands.Count > call.Arguments.Count)
        {
            var settled = Settled(operands, 0);
            yield return new TakenValue(operands[0], SettlesAt: settled == 0 ? null : operands[settled]);
        }
    }

    private static IEnumerable<TakenValue> TakenArguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, InvocationExpression? call, bool exitFollows = false)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(Peeled(arguments[i]) is SwitchExpression or CoalesceExpression && Hands(arguments, parameters, i))
            {
                var settled = Settled(arguments, i);
                yield return new TakenValue(arguments[i], call, settled == i && !exitFollows ? null : arguments[settled]);
            }
        }
    }

    internal static Expression Peeled(Expression taken)
    {
        return Operands.Unwrapped(CloneCalls.Taken(taken)) switch
        {
            ResultConstructionExpression construction => Peeled(construction.Payload),
            ResultIdentityExpression identity => Peeled(identity.Operand),
            var bare => bare,
        };
    }

    internal static int Settled(IReadOnlyList<Expression> arguments, int handed)
    {
        for(var last = arguments.Count - 1; last > handed; last--)
        {
            if(ArgumentMayThrow(arguments[last]))
            {
                return last;
            }
        }

        return handed;
    }

    internal static bool ArgumentMayThrow(Expression argument)
    {
        return argument switch
        {
            TupleLiteralExpression tuple => tuple.Elements.Any(ArgumentMayThrow),
            SpreadExpression spread => ArgumentMayThrow(spread.Operand),
            _ => MayThrow(argument),
        };
    }

    private static bool ByReference(IReadOnlyList<Parameter>? parameters, int index)
    {
        return parameters is not null && index < parameters.Count && parameters[index].Modifier.IsRef;
    }

    private static bool Lends(IReadOnlyList<Parameter>? parameters, int index)
    {
        return ByReference(parameters, index)
            || (parameters is not null && index < parameters.Count && parameters[index].Modifier.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed);
    }

    private bool NamesOneOwner(Expression selection)
    {
        return owners.OwnerOf(selection) is { } owner && !Operands.Selected(selection).Any(owners.HeldOperands.Contains)
            && !owners.HasHomeIn(owner, BodyWalker.DescendantsAndSelf(selection).ToHashSet(ReferenceEqualityComparer.Instance));
    }

    private bool IsHeldThrough(Expression leaf)
    {
        return leaf is not LocalReferenceExpression && owners.OwnerOf(leaf) is Expression held && owners.HeldOperands.Contains(held);
    }

    private object? Chosen(Expression leaf, Holdings state)
    {
        return leaf is LocalReferenceExpression { Local: var local } && state.ContainsKey(local) ? local
            : owners.LambdaParameterAt(leaf) is { } viewed && state.ContainsKey(viewed) ? viewed : Source(leaf, state);
    }

    private object? ReceiverOf(InvocationExpression call, Holdings state)
    {
        return Operands.ReceiverOf(call) is { } receiver ? Source(receiver, state)
            : owners.Receiver is { } own && state.ContainsKey(own) ? own : null;
    }

    private object? Source(Expression expression, Holdings state)
    {
        return owners.OwnerOf(expression) is { } owner && state.ContainsKey(owner) && !LifetimeOwners.RelevantOwner(owner) ? owner : null;
    }

    private bool MayThrow(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate && !callees.Contains(step.Node) && step.Node switch
        {
            AssignmentExpression { Target: LocalReferenceExpression } => false,
            Expression expression when owners.AliasableAt(expression) is Property => false,
            Expression expression => MayThrow(expression),
            ReturnStatement or BreakStatement or LocalFunctionStatement or ObjectInitializerAssignment => false,
            _ => true,
        };
    }

    internal static bool MayThrow(Expression expression)
    {
        return expression switch
        {
            CloneExpression copy when CloneCalls.Taken(copy) is var moved && !ReferenceEquals(moved, copy) => MayThrow(moved),
            // Binding a delegate can fail even when reading its receiver cannot.
            FunctionReferenceExpression reference => reference.Receiver is not (null or ThisExpression or TypeReferenceExpression)
                || reference.Captures.Count > 0,
            DefaultExpression defaulted => defaulted.Captures.Count > 0
                || (defaulted.Type is not ConcreteType { IsIntrinsic: true } && !OptionalUnion.IsOptional(defaulted.Type)),
            _ => expression is not (LiteralExpression or LocalReferenceExpression or ThisExpression
                or LambdaExpression or MethodGroupExpression or MethodReferenceExpression
                or TypeReferenceExpression or TypeLiteralExpression or NamespaceReferenceExpression or VoidLiteralExpression or TupleLiteralExpression
                or FieldReferenceExpression { Field.Modifiers.IsStatic: false }
                or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field.Modifiers.IsStatic: false } }),
        };
    }
}