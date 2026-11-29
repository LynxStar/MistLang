using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Judge a <see cref="Place"/>'s own and ancestor state first, then its worst descendant state for whole-place
/// actions (owned-fields Requirement 16):
/// a holder's lease covers its fields, and a moved field prevents whole-holder use while siblings remain
/// usable and the field can be restored. Leases end with the recipient's block. A slot write has no
/// evaluation step, so its borrow is checked at the store; other actions report at the read.
/// Borrowed, frozen and readonly ref parameters return the loan; an owned one, and every .NET-declared one an
/// owned value is passed to (ownership-v3 Requirement 11.1), takes it. Joins remember either path's
/// move; a reported use settles the place on that path, so a join keeps it settled only where every path into
/// it reported, a loop's back edge included. Linear and affine structs move like classes;
/// structs holding owned objects move into owned destinations.
/// Calls that do not move linear values and frozen lenders lent borrowed by call remain under
/// MIST-122 and MIST-061 in Carbonek.
/// </summary>
internal sealed partial class OwnershipFlow(
    AnalysisContext context,
    ThisTiers tiers,
    IReadOnlyDictionary<LocalVariable, object> declaringBlocks,
    WithScopes scopes,
    IReadOnlyDictionary<object, object> parents,
    Method? owning,
    LocalOwnership? inferred = null,
    LocalVariable? self = null,
    IReadOnlySet<LocalVariable>? own = null,
    IReadOnlySet<Expression>? handOuts = null,
    IReadOnlySet<LocalVariable>? moving = null) : IFlowLattice<OwnershipFlow.State>
{
    private readonly LocalOwnership locals = inferred ?? LocalOwnership.Empty;

    private readonly IReadOnlySet<Expression> refused = handOuts ?? new HashSet<Expression>();

    private readonly bool dropsSelf = self is not null && DropsSelf(self, inferred ?? LocalOwnership.Empty, tiers);

    private readonly RootTier? selfTier = self is null ? null : DropsSelf(self, inferred ?? LocalOwnership.Empty, tiers) ? RootTier.Owned : RootTiers.Of(self, inferred ?? LocalOwnership.Empty, tiers);

    public static readonly State Nothing = new(
        ImmutableDictionary<Place, Moved>.Empty,
        ImmutableDictionary.Create<LocalVariable, ImmutableHashSet<Loan>>(ReferenceEqualityComparer.Instance),
        ImmutableHashSet<Place>.Empty,
        ImmutableDictionary<Block, ImmutableHashSet<object>>.Empty,
        ImmutableDictionary<Place, ImmutableHashSet<object>>.Empty,
        ImmutableDictionary.Create<object, ImmutableHashSet<Pin>>(ReferenceEqualityComparer.Instance),
        ImmutableDictionary.Create<object, ImmutableHashSet<Loan>>(ReferenceEqualityComparer.Instance))
    {
        Unentered = ImmutableDictionary.Create<LocalVariable, ImmutableHashSet<Place>>(ReferenceEqualityComparer.Instance),
    };

    internal enum Lease
    {
        ReadonlyRef,
        Ref,
        Frozen,
        Borrowed,
        Copied,
        Slot,
    }

    internal enum Held
    {
        Live,
        ReadonlyRef,
        Ref,
        Copied,
        Frozen,
        Borrowed,
        Moved,
    }

    internal enum Action
    {
        Read,
        Write,
        View,
        Freeze,
        Borrow,
        Move,
        SlotBorrow,
        Exchange,
    }

    internal sealed record Moved(object Node, bool Dropped);

    internal sealed record Loan(Place Lender, Lease Kind, object Value)
    {
        public bool Interior { get; init; }

        public bool Pending { get; init; }

        public ContextRead? Reading { get; init; }
    }

    internal sealed record State(
        ImmutableDictionary<Place, Moved> Moved,
        ImmutableDictionary<LocalVariable, ImmutableHashSet<Loan>> Leases,
        ImmutableHashSet<Place> Complained,
        ImmutableDictionary<Block, ImmutableHashSet<object>> Installed,
        ImmutableDictionary<Place, ImmutableHashSet<object>> Values,
        ImmutableDictionary<object, ImmutableHashSet<Pin>> Pinned,
        ImmutableDictionary<object, ImmutableHashSet<Loan>> Awaiting)
    {
        public ImmutableDictionary<LocalVariable, ImmutableHashSet<Place>> Unentered { get; init; } = ImmutableDictionary.Create<LocalVariable, ImmutableHashSet<Place>>(ReferenceEqualityComparer.Instance);
    }

    public State Entry(SourceRoot root)
    {
        if(root.Member is not Constructor { ChainedConstructor: { } target, Body: { } body } constructor || !ReferenceEquals(body, root.Root))
        {
            return Nothing;
        }

        var state = Nothing;

        for(var i = 0; i < constructor.ChainArgumentsList.Count && i < target.ParametersList.Count; i++)
        {
            var argument = constructor.ChainArgumentsList[i];

            if(ForeignMembers.Taken(target.ParametersList[i], target, argument, OwnedSlots.Clones).Ownership == OwnershipKind.Owned
                && !DeclarationTiers.Refuses(target.ParametersList[i], target, OwnedSlots.Clones))
            {
                state = MovedSources(argument, RefusedLeaves.For(argument, context), locals, self).Where(Tracked)
                    .Aggregate(state, (current, source) => current with { Moved = current.Moved.SetItem(source, new Moved(argument, Dropped: false)) });
            }
        }

        return state;
    }

    public State Join(State left, State right)
    {
        var moved = left.Moved;

        foreach(var (place, move) in right.Moved)
        {
            if(!moved.ContainsKey(place))
            {
                moved = moved.Add(place, move);
            }
        }

        return new State(moved, JoinLeases(left.Leases, right.Leases), left.Complained.Intersect(right.Complained), MergeValues(left.Installed, right.Installed), JoinValues(left.Values, right.Values),
            JoinPins(left.Pinned, right.Pinned), JoinAwaiting(left.Awaiting, right.Awaiting))
        {
            Unentered = JoinUnentered(left.Unentered, right.Unentered),
        };
    }

    public bool Same(State left, State right)
    {
        return left.Moved.Count == right.Moved.Count
            && left.Moved.Keys.All(right.Moved.ContainsKey)
            && left.Leases.Count == right.Leases.Count
            && left.Leases.All(pair => right.Leases.TryGetValue(pair.Key, out var loans) && pair.Value.SetEquals(loans))
            && left.Complained.SetEquals(right.Complained)
            && SameValues(left.Installed, right.Installed)
            && SameValues(left.Values, right.Values)
            && SamePins(left.Pinned, right.Pinned)
            && SameAwaiting(left.Awaiting, right.Awaiting)
            && left.Unentered.Count == right.Unentered.Count
            && left.Unentered.All(pair => right.Unentered.TryGetValue(pair.Key, out var holders) && pair.Value.SetEquals(holders));
    }

    public State Transfer(State state, FlowStep step)
    {
        state = Unpinned(state, step);

        if(ImplicitSelf(step) is { } implicitSelf)
        {
            state = Settled(state, implicitSelf);
        }

        return Pinning(Awaited(HandOffs(state, Transferred(StoresSettled(state, step), step), step), step), step);
    }

    private State StoresSettled(State state, FlowStep step)
    {
        var targets = step switch
        {
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } => Deconstructions.Pairs(assignment).Select(pair => pair.Target),
            { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound } => [compound.Target],
            _ => [],
        };

        foreach(var target in targets.Where(StoredInPlace))
        {
            var written = PlaceOf(target) ?? Place.Nearest(((MemberAccessExpression)target).Receiver, self, Referred);

            foreach(var lender in written?.AncestorsAndSelf().Where(candidate => Has(state, candidate, Lease.Borrowed)) ?? [])
            {
                state = state with { Complained = state.Complained.Add(lender) };
            }
        }

        return state;
    }

    private State Transferred(State state, FlowStep step)
    {
        if(SnapshotAt(step) is { } snapshot)
        {
            return state with { Moved = Without(state.Moved, snapshot.Place).SetItem(snapshot.Place, new Moved(snapshot.Pattern, Dropped: false)) };
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression }
            && expression is not (ResultIdentityExpression or ElementReadExpression) && ResultTransfers.Source(expression) is { } transfer && Place.Of(transfer) is { } transferred)
        {
            return Refused(transfer) ? state : Move(state, transferred, expression);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: var operation } && CallArguments.IsOperatorCall(operation))
        {
            state = MoveArguments(state, operation);
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration }:
                state = BindValue(state, declaration.Local, declaration.Initializer, declaration);

                if(declaration.Initializer is not { } initializer)
                {
                    return state;
                }

                var sources = MovedSources(initializer).ToList();
                if(LeaseOf(declaration.Local) is { } lease)
                {
                    if(declaration.Local.IsRef)
                    {
                        return state with { Leases = state.Leases.SetItem(declaration.Local, RefLoansOf(state, initializer, lease)) };
                    }

                    var loans = sources.SelectMany(source => ValuesOf(state.Values, source).Select(value => new Loan(source, lease, value))).ToImmutableHashSet();
                    return state with { Leases = state.Leases.SetItem(declaration.Local, loans) };
                }

                return declaration.Local.IsRef ? state : sources.Where(source => MovesInto(declaration.Local, source)).Aggregate(state, (current, source) => Move(current, source, initializer));

            case { Kind: FlowStepKind.Evaluate, Node: Expression read } when PlaceOf(read) is { } place:
                return Install(Settled(state, place), read);

            case { Kind: FlowStepKind.Bind, Variable: { } bound }:
                return Bound(state, bound, step.Node);

            case { Kind: FlowStepKind.Enter, Variable: { } entered }:
                return state with { Unentered = state.Unentered.Remove(entered) };

            case { Kind: FlowStepKind.Introduce, Node: WithBlockStatement introduced, Variable: { } binding }:
                var entering = state;
                state = Install(BindValue(state, binding, introduced.Value, introduced), introduced);
                return Takes(introduced, binding) ? MovedSources(introduced.Value).Aggregate(state, (current, source) => Move(current, source, introduced.Value, entering)) : LeaseBinding(state, introduced, binding);

            case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } target }:
                return Introduced(state, deconstruction, target);

            case { Kind: FlowStepKind.Leave, Node: var key }:
                state = Unreserved(key is Block block ? ReleaseBinding(LeaveInstallation(state, block), block) : state, key);

                return state with
                {
                    Leases = state.Leases.RemoveRange(
                        state.Leases.Keys.Where(recipient => declaringBlocks.TryGetValue(recipient, out var home) && ReferenceEquals(home, key))),
                };

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression { Target: LocalReferenceExpression target } compound }:
                return Tracked(Place.Of(target.Local)) ? BindValue(state, target.Local, compound, compound, assignment: true) : state;

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                return Overlaps(step.Node) ? state : Written(state, step.Node, [.. Exchanges.Stores(step.Node).Select(store => (store.Target, store.Value, (Expression?)null))], coalescing: false);

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                return Stored(state, compound.Target, compound);

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                return Written(state, assignment, [.. Deconstructions.Elements(assignment)], assignment.IsCoalescing);

            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } returned } }:
                return MovedSources(returned).Aggregate(state, (current, source) => Move(current, source, returned));

            case { Kind: FlowStepKind.Evaluate, Node: TupleLiteralExpression tuple } when Builds(tuple):
                return Built(state, tuple);

            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression invocation }:
                state = Refreshed(MoveArguments(state, invocation), invocation);

                if(Consumes(invocation))
                {
                    foreach(var held in ReceiverPlaces(invocation).Where(Tracked).Where(place => !MoveRefused(state, place)))
                    {
                        state = state with { Moved = Without(state.Moved, held).SetItem(held, new Moved(invocation.Node, IsDrop(invocation))) };
                    }
                }

                return state;

            case { Kind: FlowStepKind.Evaluate, Node: NewExpression creation }:
                return Refreshed(MoveArguments(state, creation), creation);

            case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false } entry }:
                if(entry.Add is not null)
                {
                    return MoveArguments(state, entry);
                }

                return TakesEntry(entry) ? MovedSources(entry.Value).Aggregate(state, (current, source) => Move(current, source, entry.Value)) : state;

            default:
                return state;
        }
    }

    private State Stored(State state, Expression target, Expression value)
    {
        if(target is LocalReferenceExpression)
        {
            return state;
        }

        if(PlaceOf(target) is { } slot)
        {
            state = state with { Moved = Without(state.Moved, slot).Remove(slot) };
        }

        return TakesStore(target) ? StoredSources(state, target, value).Aggregate(state, (current, source) => Move(current, source, value)) : state;
    }

    // A lease stored into the whole of this is the escape JudgeEscapes refuses, so it moves nothing and is not refused twice.
    private IEnumerable<Place> StoredSources(State state, Expression target, Expression value)
    {
        return OwnershipAnalyzer.Unwrapped(target) is ThisExpression
            ? locals.Selected(value).Where(leaf => !refused.Contains(leaf) && LentIn(state, leaf, _ => string.Empty) is null).SelectMany(Placed).Distinct()
            : MovedSources(value);
    }

    private static bool TakesStore(Expression target)
    {
        return ThisTiers.OwnedSlot(target) is not null || ForeignMembers.Setter(target) is not null
            || (target is ThisExpression && OwnedTypes.IsOwnedValue(target.Type, OwnedSlots.Clones));
    }

    private static bool TakesEntry(ObjectInitializerAssignment entry)
    {
        return OwnedProvenance.OwnershipOf(entry.Member, holder: null, OwnedSlots.Clones) == OwnershipKind.Owned
            || (entry.Member is PropertyResult { Property: var property } && ForeignMembers.Is(property));
    }

    private static string? Path(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression local => local.Local.Name,
            ThisExpression => "this",
            FieldReferenceExpression field => field.Field.Name,
            PropertyReferenceExpression property => property.Property.Name,
            MemberAccessExpression access => Path(access.Receiver) is { } receiver ? $"{receiver}.{access.MemberName}" : access.MemberName,
            IndexExpression index => Path(index.Receiver) is { } receiver ? $"{receiver}[]" : null,
            _ => null,
        };
    }

    private static bool ConsumesResultArgument(Expression argument, ParameterModifier taken)
    {
        return taken.Ownership == OwnershipKind.Owned
            || (ResultTransfers.Payloads(argument.Type).Count > 0 && !taken.IsRef && taken.Ownership is not (OwnershipKind.Borrowed or OwnershipKind.Frozen));
    }

    private State MoveArguments(State state, object call)
    {
        var pairs = CallArguments.WithContext(call, OwnedSlots.Clones);
        var lent = call is InvocationExpression invocation && ReceiverAction(invocation, tiers) is Action.Borrow or Action.Freeze or Action.View
            ? ReceiverPlaces(invocation).ToList() : [];

        foreach(var (argument, _, taken) in pairs)
        {
            if(ConsumesResultArgument(argument, taken))
            {
                state = MovedSources(argument).Where(source => InstalledHit(state, source) is null && !lent.Any(held => held.Equals(source) || held.IsAncestorOf(source) || source.IsAncestorOf(held)))
                    .Aggregate(state, (current, source) => Move(current, source, argument));
            }
            else if(CallAction(argument, taken) is Action.Borrow or Action.Freeze or Action.View or Action.Write or Action.SlotBorrow)
            {
                lent.AddRange(PinnedPlaces(argument));
            }
        }

        return ConsumedSpreads(call, pairs).Aggregate(state, (current, operand) => MovedSources(operand).Aggregate(current, (moved, source) => Move(moved, source, operand)));
    }

    private IEnumerable<Expression> ConsumedSpreads(object call, IReadOnlyList<CallArgument> pairs)
    {
        return OwnedDestinations.ConsumedSpreads(call, pairs, context.Model.TypeInterner).Select(spread => spread.Operand);
    }

    private bool Refused(Expression value)
    {
        return refused.Contains(value) || refused.Contains(OwnershipAnalyzer.Unwrapped(value));
    }

    private IEnumerable<Place> MovedSources(Expression value)
    {
        return locals.Selected(value).Where(leaf => !refused.Contains(leaf)).SelectMany(Placed).Distinct();
    }

    internal static IEnumerable<Place> MovedSources(Expression value, IReadOnlySet<Expression> refused, LocalOwnership? locals = null, LocalVariable? self = null)
    {
        return (locals ?? LocalOwnership.Empty).Selected(value).Where(leaf => !refused.Contains(leaf)).SelectMany(leaf => LocalOwnership.Sources(leaf, self)).Distinct();
    }

    private IEnumerable<Place> Placed(Expression leaf)
    {
        var copy = CopyHolding(leaf);
        var roots = copy is null ? [] : locals.AliasesOf(copy);

        return roots.Count > 1
            ? roots.SelectMany(root => LocalOwnership.Sources(leaf, self, local => ReferenceEquals(local, copy) ? root : Referred(local))).Distinct()
            : LocalOwnership.Sources(leaf, self, Referred);
    }

    private static LocalVariable? CopyHolding(Expression leaf)
    {
        var current = OwnershipAnalyzer.Resolved(leaf);

        while(current is MemberAccessExpression { Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Resolved(receiver);
        }

        return current is LocalReferenceExpression { Local: { IsRef: false } copy } && !ReferenceEquals(current, OwnershipAnalyzer.Resolved(leaf)) ? copy : null;
    }

    private Place? PlaceOf(Expression expression)
    {
        return Place.Of(expression, self, Referred);
    }

    private Expression? Referred(LocalVariable local)
    {
        return local.IsRef ? Aliased(local) : locals.AliasOf(local);
    }

    private bool IsSelf(LocalVariable local)
    {
        return self is not null && ReferenceEquals(local, self);
    }

    private static bool ThroughLease(Place place)
    {
        return place.Via.Any(alias => alias is { IsRef: true, IsReadonly: true, Parameter: null });
    }

    private State Settled(State state, Place place)
    {
        if(state.Moved.TryGetValue(place, out var moved))
        {
            return state with { Moved = state.Moved.Remove(place), Values = state.Values.SetItem(place, [new Refresh(moved, place)]) };
        }

        return Has(state, place, Lease.Borrowed) ? state with { Complained = state.Complained.Add(place) } : state;
    }

    private State Move(State state, Place place, Expression at, State? judged = null)
    {
        return Tracked(place) && !EndsTested(place, at, Action.Move) && !(place is { IsRoot: true, Via.IsEmpty: true } && DeclaredLease(place.Root)) && !ThroughLease(place) && !MoveRefused(judged ?? state, place)
            ? state with { Moved = Without(state.Moved, place).SetItem(place, new Moved(at, Dropped: false)) }
            : state;
    }

    /// <summary>
    /// A move the judge refuses for what holds the place (an installation, a loan, a lease of it or of a field below it)
    /// moves nothing, so a later use of the place is not reported a second time as a use after a move.
    /// </summary>
    private bool MoveRefused(State state, Place place)
    {
        return (place is { IsRoot: true, Via.IsEmpty: true } && DeclaredLease(place.Root)) || InstalledHit(state, place) is not null || LoanAccess(state, place) is not null
            || place.AncestorsAndSelf().Any(candidate => Has(state, candidate, Lease.Borrowed))
            || Lent(state, place, Action.Move, evaluated: true) is not null || Blocking(state, place, Action.Move) is not null;
    }

    private static State Forget(State state, LocalVariable local)
    {
        return state with
        {
            Moved = state.Moved.RemoveRange(state.Moved.Keys.Where(place => ReferenceEquals(place.Root, local))),
            Leases = state.Leases.Remove(local),
        };
    }

    private static ImmutableDictionary<Place, Moved> Without(ImmutableDictionary<Place, Moved> moved, Place place)
    {
        return moved.RemoveRange(moved.Keys.Where(place.IsAncestorOf));
    }

    private bool Has(State state, Place place, Lease kind)
    {
        return Loans(state, place).Any(lease => lease.Kind == kind);
    }

    private IEnumerable<Loan> Loans(State state, Place place)
    {
        var values = ValuesOf(state.Values, place);
        return AllLoans(state).Where(loan => loan.Lender.Equals(place) && (loan.Kind is Lease.ReadonlyRef or Lease.Ref || values.Contains(loan.Value)));
    }

    private Lease? LeaseOf(LocalVariable recipient)
    {
        return RootTiers.Of(recipient, locals, tiers) switch
        {
            RootTier.Borrowed => Lease.Borrowed,
            RootTier.SlotLease => Lease.Slot,
            RootTier.Frozen => Lease.Frozen,
            RootTier.Copied => Lease.Copied,
            RootTier.ReadonlyRef => Lease.ReadonlyRef,
            RootTier.Owned when !recipient.IsRef => null,
            _ => locals.Failed(recipient) ? null : RefLease(recipient),
        };
    }

    private static Lease? RefLease(LocalVariable recipient)
    {
        return recipient switch
        {
            { IsRef: true, IsReadonly: true } => Lease.ReadonlyRef,
            { IsRef: true } => Lease.Ref,
            _ => null,
        };
    }

    private bool MovesInto(LocalVariable recipient, Place source)
    {
        if((!recipient.IsRef && LeaseOf(recipient) is not null) || locals.Failed(recipient))
        {
            return false;
        }

        if(LocalOwnership.IsCandidate(recipient))
        {
            return locals.Of(recipient) == ThisTier.Owned && (IsSelf(source.Root) ? Tracked(source) : locals.Of(source.Root) == ThisTier.Owned);
        }

        return Place.Tracked(source) || DeclarationTiers.Honoured(recipient, OwnedSlots.Clones) == OwnershipKind.Owned || OwningSlot(recipient);
    }

    private bool OwningSlot(LocalVariable recipient)
    {
        return recipient.Parameter?.Modifier is { IsRef: true, Ownership: OwnershipKind.Borrowed }
            || (recipient is { IsRef: true, Parameter: null } && Aliased(recipient) is { } named && OwnedTargets.Of(named, OwnsBinding, Aliased, OwnedSlots.Clones) is not null);
    }

    private bool Takes(WithBlockStatement scope, LocalVariable binding)
    {
        return OwnedSlots.IsOwnedValue(binding.Type) && !binding.IsRef && binding.Ownership is not (OwnershipKind.Borrowed or OwnershipKind.Frozen) && !locals.IsView(scope.Value);
    }

    private bool Tracked(Place place)
    {
        if(IsSelf(place.Root))
        {
            return selfTier == RootTier.Owned && !(dropsSelf && place.IsRoot);
        }

        return !locals.Failed(place.Root) && (Place.Tracked(place) || (LocalOwnership.IsCandidate(place.Root) && locals.Of(place.Root) == ThisTier.Owned) || locals.OwnsBinding(place.Root));
    }

    private static bool DropsSelf(LocalVariable self, LocalOwnership locals, ThisTiers tiers)
    {
        return ThisPlaces.OriginOf(self) is var (member, body) && member is Method drop && ReferenceEquals(drop.Body, body)
            && OwnershipAnalyzer.IsOwnDrop(drop) && RootTiers.Of(self, locals, tiers) != RootTier.Owned;
    }

    private bool Stateful(Place place)
    {
        return Tracked(place) || (IsSelf(place.Root) ? selfTier is not null : RootTiers.Of(place.Root, locals, tiers) is not null);
    }

    internal static bool Changeable(IMistType type)
    {
        return !Origins.IsUnchangeable(type) || OwnedSlots.IsOwnedValue(type);
    }

    private static bool IsDrop(InvocationExpression invocation)
    {
        return invocation.Method is { Name: "Drop", ParametersList.Count: 0 } method
            && (ThisTiers.ReceiverOf(invocation) is { } receiver
                ? OwnershipAnalyzer.Substructural(receiver.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine
                : invocation.Receiver is MethodReferenceExpression && ThisTiers.DropsReceiver(method));
    }
}