using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class OwnershipFlow
{
    public void Judge(FlowGraph graph, State entry)
    {
        var solution = FlowSolution<State>.Solve(graph, this, entry);
        solution.Replay((state, step) => Judge(graph, state, step));

        foreach(var loop in graph.Loops)
        {
            if(!solution.Reaches(loop.Latch))
            {
                continue;
            }

            IReadOnlyList<Expression> repeated = parents.GetValueOrDefault(loop.Body) switch
            {
                WhileStatement guarded => [guarded.Condition],
                ForStatement counted => [.. new[] { counted.Condition, counted.Iterator }.OfType<Expression>()],
                _ => [],
            };
            var inside = repeated.Prepend<object>(loop.Body).SelectMany(BodyWalker.DescendantsAndSelf).ToHashSet(ReferenceEqualityComparer.Instance);
            var rebound = repeated.FirstOrDefault();
            var state = loop.Latch.Steps.Aggregate(solution.At(loop.Latch), Transfer);

            foreach(var (place, move) in state.Moved)
            {
                if(move.Node is Expression { Node: { } at } expression && inside.Contains(expression)
                    && !(declaringBlocks.TryGetValue(place.Root, out var home) && (inside.Contains(home) || ReferenceEquals(home, rebound))))
                {
                    context.Report(ProgramAnalysisDiagnostics.LoopMove, at, [expression], new NameValue(place.Display));
                }
            }
        }
    }

    private void Judge(FlowGraph graph, State state, FlowStep step)
    {
        judged = (graph, step);
        JudgeEscapes(state, step);
        JudgeGrant(state, step);
        JudgeBind(state, step);
        JudgeSteps(graph, state, step);
        JudgePins(state, step);
        JudgeTasks(state, step);
    }

    private void JudgeSteps(FlowGraph graph, State state, FlowStep step)
    {
        if(ImplicitSelf(step) is { } implicitSelf)
        {
            JudgeSelfRead(state, (Expression)step.Node, implicitSelf);
            state = Settled(state, implicitSelf);
        }

        if(SnapshotAt(step) is { } snapshot)
        {
            if(state.Moved.TryGetValue(snapshot.Place, out var moved))
            {
                if(!ReferenceEquals(moved.Node, snapshot.Pattern))
                {
                    context.Report(ProgramAnalysisDiagnostics.UseAfterMove, snapshot.Source.Node, [snapshot.Source],
                        new NameValue(snapshot.Place.Display), new EnumValue(moved.Dropped ? "dropped" : "moved"));
                }
            }
            else
            {
                JudgeAction(state, snapshot.Place, snapshot.Source, Action.Move);
            }

            return;
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression }
            && expression is not (ResultIdentityExpression or ElementReadExpression) && ResultTransfers.Source(expression) is { } transfer && Place.Of(transfer) is { } transferred && Place.Tracked(transferred))
        {
            JudgeAction(state, transferred, transfer, Action.Move);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: var operation } && CallArguments.IsOperatorCall(operation))
        {
            JudgeArguments(state, CallScope(state), operation);
            JudgeHolderLends(state, operation);
        }

        foreach(var anchor in ContextAnchors(step))
        {
            JudgeArguments(state, CallScope(state), anchor, FlowGraphs.Shared.Reads.ArgumentsOf(anchor));
            JudgeHolderPairs(Live(state), FlowGraphs.Shared.Reads.ArgumentsOf(anchor));
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: Expression read } when PlaceOf(read) is { } place:
                JudgeRead(state, read, place);

                if(scopes.EnteredAt(read) is { } entered && InstalledHit(state, place) is { } alreadyInstalled)
                {
                    var contextView = place.Root.IsContextBound && ValuesOf(state.Values, place).OfType<LocalVariable>()
                        .Any(value => value.IsContextBound || NonOwningKind(value) is not null);

                    if(!locals.IsView(entered.Value) || (place.Root.IsContextBound && !contextView))
                    {
                        RefuseInstalledConsumption(alreadyInstalled, read, "install");
                    }
                }

                if(scopes.EnteredAt(read) is { } entering && !locals.IsView(entering.Value)
                    && LoanAccess(state, place) is { } loan)
                {
                    RefuseLoanConsumption(place, read, "install", loan);
                }

                break;

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer } declaration }:
                foreach(var source in LeaseOf(declaration.Local) is not null && !declaration.Local.IsRef ? LentSources(initializer) : MovedSources(initializer))
                {
                    if(LeaseOf(declaration.Local) is { } lease)
                    {
                        JudgeAction(state, source, initializer, Lending(lease));
                    }
                    else if(declaration.Local.IsRef)
                    {
                        JudgeAction(state, source, initializer, Action.View);
                    }
                    else if(Tracked(source) && MovesInto(declaration.Local, source))
                    {
                        JudgeAction(state, source, initializer, Action.Move);
                    }
                }

                break;

            case { Kind: FlowStepKind.Introduce, Node: WithBlockStatement scope, Variable: { } binding } when Takes(scope, binding):
                foreach(var source in MovedSources(scope.Value).Where(Tracked))
                {
                    JudgeAction(state, source, scope.Value, Action.Move);
                }

                break;

            case { Kind: FlowStepKind.Introduce, Node: WithBlockStatement scope, Variable: { } binding }:
                JudgeBindingLease(state, scope, binding);
                break;

            case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } target }:
                JudgeIntroduced(state, deconstruction, target);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                JudgeStores(graph, state, step.Node, [.. Deconstructions.Elements(assignment)]);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                JudgeStores(graph, state, step.Node, [.. Exchanges.Stores(step.Node).Select(store => (store.Target, store.Value, (Expression?)null))]);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: TupleLiteralExpression tuple } when Builds(tuple):
                JudgeBuilt(state, tuple);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression { Target: LocalReferenceExpression target } }
                when PlaceOf(target) is { } read:
                JudgeRead(state, target, read);
                JudgeThroughAlias(state, CallScope(state), target);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                JudgeWrite(StoredInPlace(compound.Target) ? Live(state, graph, compound) : state, compound.Target, compound);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } value, IsRef: false } }:
                foreach(var returned in MovedSources(value))
                {
                    if(InstalledHit(state, returned) is { } installed)
                    {
                        RefuseInstalledConsumption(installed, value, "return");
                    }
                    else if(LoanAccess(state, returned) is { } loanKind)
                    {
                        RefuseLoanConsumption(returned, value, "return", loanKind);
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression invocation }:
                var call = CallScope(state);
                var receiver = ThisTiers.ReceiverOf(invocation) ?? invocation;
                var acting = ReceiverAction(invocation, tiers);
                JudgeSelfDrop(invocation);

                foreach(var held in ReceiverPlaces(invocation))
                {
                    JudgeReceiver(state, invocation, receiver, held);
                    call = Stateful(held) && (acting != Action.Move || Tracked(held)) ? Hold(call, held, receiver, acting) : call;
                }

                JudgeArguments(state, call, invocation);
                JudgeHolderLends(state, invocation);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: NewExpression creation }:
                JudgeArguments(state, CallScope(state), creation);
                JudgeHolderLends(state, creation);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false } entry }:
                if(entry.Add is not null)
                {
                    JudgeArguments(state, CallScope(state), entry);
                }
                else if(TakesEntry(entry))
                {
                    foreach(var source in MovedSources(entry.Value).Where(Tracked))
                    {
                        JudgeAction(state, source, entry.Value, Action.Move);
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: LambdaExpression or AsyncBlockExpression or LocalFunctionStatement } when graph.Nested.TryGetValue(step.Node, out var nested):
                var inner = new OwnershipFlow(context, tiers, declaringBlocks, scopes, parents, locals, self, Captures.Of(step.Node)?.Own ?? own, refused, movers);
                inner.Judge(nested, state);
                break;
        }
    }

    private void JudgeRead(State state, Expression read, Place place)
    {
        if(state.Moved.TryGetValue(place, out var move))
        {
            if(!ReferenceEquals(move.Node, read) && !IsReceiverOf(move.Node, read) && !IsPendingCloneOf(move.Node, read)
                && !(move.Node is Expression moved && OwnershipAnalyzer.Selected(moved).Any(leaf => ReferenceEquals(leaf, read))))
            {
                context.Report(ProgramAnalysisDiagnostics.UseAfterMove, read.Node, [read], new NameValue(place.Display), new EnumValue(move.Dropped ? "dropped" : "moved"));
            }
        }
        else if(BorrowedUnder(state, read, place) is { } borrowed)
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, read.Node, [read], new NameValue(borrowed.Display), new EnumValue("access"), new EnumValue("borrowed"), Reading(state, borrowed, read));
        }
        else if(Whole(read) && !Consumed(read))
        {
            JudgeComposite(state, place, read, Action.Read);
        }
    }

    // A read is the access of every name it goes through, so a loan those names hold is theirs and never meets it.
    private Place? BorrowedUnder(State state, Expression read, Place place)
    {
        var named = OwnershipAnalyzer.Resolved(read) is LocalReferenceExpression ? Placed(read, lending: true) : [place];
        return named.FirstOrDefault(candidate => Loans(state, candidate, LoansOutside(state, candidate.Via)).Any(loan => loan.Kind == Lease.Borrowed));
    }

    private (FlowGraph Graph, FlowStep Step)? judged;

    /// <summary>
    /// The state a context read is judged in: a lease local's loans count only while some path from this step still uses it
    /// (<see cref="LaterUses"/>), or a live lease or a pending task holds a loan of it, or a <c>with</c> installs it.
    /// </summary>
    private State Live(State state)
    {
        if(judged is not var (graph, step))
        {
            return state;
        }

        var live = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<LocalVariable>(state.Leases.Keys.Where(holder => OwnershipAnalyzer.IsInstalledContext(holder) || LaterUses.After(graph, step, holder))
            .Concat(state.Awaiting.Values.SelectMany(loans => loans).Select(loan => loan.Lender.Root)));

        while(pending.TryPop(out var holder))
        {
            if(live.Add(holder) && state.Leases.TryGetValue(holder, out var loans))
            {
                foreach(var loan in loans)
                {
                    pending.Push(loan.Lender.Root);
                }
            }
        }

        return state with { Leases = state.Leases.RemoveRange(state.Leases.Keys.Where(holder => !live.Contains(holder))) };
    }

    private void JudgeLender(State state, Expression lender, Place place)
    {
        if(place.AncestorsAndSelf().Reverse().FirstOrDefault(held => Has(state, held, Lease.Borrowed)) is { } borrowed)
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, lender.Node, [lender], new NameValue(borrowed.Display), new EnumValue("access"), new EnumValue("borrowed"), Reading(state, borrowed, lender));
        }
        else
        {
            JudgeComposite(state, place, lender, Action.Read);
        }
    }

    private void JudgeSelfRead(State state, Expression at, Place place)
    {
        if(state.Moved.TryGetValue(place, out var move))
        {
            if(!ReferenceEquals(move.Node, at))
            {
                context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(place.Display), new EnumValue(move.Dropped ? "dropped" : "moved"));
            }
        }
        else if(Has(state, place, Lease.Borrowed))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(place.Display), new EnumValue("access"), new EnumValue("borrowed"), Reading(state, place, at));
        }
    }

    private void JudgeWrite(State state, Expression target, Expression value)
    {
        _ = JudgeWrite(state, CallScope(state), target, value);
    }

    private State JudgeWrite(State state, State call, Expression target, Expression value)
    {
        if(LocalStoragePath.Of(target) is { Receiver: not null } storage && state.Moved.ContainsKey(Place.Of(storage.Local)))
        {
            JudgeRead(state, target, Place.Of(storage.Local));
        }

        var implicitSelf = self is not null && target is FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false }
            ? Place.Of(self) : null;

        if(implicitSelf is not null)
        {
            JudgeSelfRead(state, target, implicitSelf);
        }

        var (written, at) = SetterHolder(target) is { } receiver && Place.Nearest(receiver, self, Referred) is { } holder ? (holder, receiver)
            : implicitSelf is not null ? (implicitSelf, target) : (null, null);

        var inPlace = StoredInPlace(target);

        if(PlaceOf(target) is { } slot)
        {
            _ = Refuses(state, slot, target, Action.Write, evaluated: false, inPlace);
        }
        else if(written is not null && at is not null && Lent(state, written, Action.Write, evaluated: !inPlace, inPlace) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)), Reading(state, lent, at));
        }
        else
        {
            JudgeSetterWrite(state, target, written, at);
        }

        if(TakesStore(target))
        {
            foreach(var stored in MovedSources(value).Where(Tracked).ToList())
            {
                if(!RefusedInCall(call, stored, value, Action.Move))
                {
                    JudgeAction(state, stored, value, Action.Move);
                }

                call = Hold(call, stored, value, Action.Move);
            }
        }

        return call;
    }

    private void JudgeArguments(State state, State call, object node)
    {
        JudgeArguments(state, call, node, CallArguments.WithContext(node, OwnedSlots.Clones));
    }

    private void JudgeArguments(State state, State call, object node, IReadOnlyList<CallArgument> pairs)
    {
        foreach(var operand in ConsumedSpreads(pairs))
        {
            call = JudgeMoves(state, call, operand, into: null);
        }

        foreach(var (argument, _, modifier) in pairs)
        {
            var taken = CallAction(argument, modifier);

            if(FlowGraphs.Shared.Reads.ReadOf(argument) is not null && PlaceOf(argument) is { } lent && Installed(state, lent))
            {
                JudgeLender(Live(state), argument, lent);
            }

            if(taken is { } lending && RequiresLive(lending))
            {
                call = JudgeSlotBorrow(state, call, argument, TakesContext(node));
                continue;
            }

            var places = (taken == Action.Move ? MovedSources(argument) : LentSources(argument)).Where(Stateful).ToList();

            if(taken == Action.Write && places.Count == 0)
            {
                JudgeHolderWrite(state, call, argument);
            }

            call = taken is Action.Write or Action.View && places.Count == 0 ? HoldInside(call, argument, taken.Value) : call;

            foreach(var place in places)
            {
                if(taken is { } action)
                {
                    _ = RefusedInCall(call, place, argument, action);
                }

                if(taken is Action.Borrow or Action.Write && JudgeGuardEnds(place, argument, taken.Value))
                {
                    continue;
                }

                if(taken is Action.Borrow && InstalledUnder(state, place, itself: false) is { } installedBelow)
                {
                    RefuseInstalledConsumption(installedBelow, argument, "lend");
                    continue;
                }

                if(taken is Action.Borrow && Lent(FlowGraphs.Shared.Reads.ReadOf(argument) is null ? state : Live(state), place, Action.Write, evaluated: true) is var (frozen, kind))
                {
                    context.Report(ProgramAnalysisDiagnostics.LeaseViolation, argument.Node, [argument], new NameValue(frozen.Display), new EnumValue(Verb(Action.Borrow)), new EnumValue(Display(kind)),
                        Reading(state, frozen, argument));
                    continue;
                }

                if(!Tracked(place) && !(taken == Action.Move && place.Root.IsContextBound))
                {
                    continue;
                }

                if(!modifier.IsRef && modifier.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                    && InstalledHit(state, place) is { } installed)
                {
                    RefuseInstalledConsumption(installed, argument, "pass");
                }
                else if(!modifier.IsRef && modifier.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                    && LoanAccess(state, place) is { } loanKind)
                {
                    RefuseLoanConsumption(place, argument, "pass", loanKind);
                }
                else if(!modifier.IsRef && ConsumesResultArgument(argument, modifier))
                {
                    JudgeAction(state, place, argument, Action.Move);
                }
            }

            if(taken is { } held)
            {
                call = places.Where(place => held != Action.Move || Tracked(place)).Aggregate(call, (current, place) => Hold(current, place, argument, held));
            }
        }
    }

    private void JudgeSelfDrop(InvocationExpression invocation)
    {
        var member = context.MemberOf(invocation);
        if(invocation.Method is not { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false } method || member is null
            || !(ThisTiers.DropsReceiver(method) || tiers.Required(method) == ThisTier.Owned)
            || !(ThisTiers.ReceiverOf(invocation) is { } receiver ? OwnershipAnalyzer.Unwrapped(receiver) is ThisExpression : CallOperands.OnThis(invocation)))
        {
            return;
        }

        var provided = ThisTiers.Source(member, context.RootOf(invocation), tiers);
        if(provided == ThisTier.Owned)
        {
            return;
        }

        var at = ThisTiers.ReceiverOf(invocation) ?? invocation;
        context.Report(
            ProgramAnalysisDiagnostics.ThisTierMismatch, at.Node, [at], new EnumValue("call"), new NameValue(method.Name), new EnumValue("owned"),
            new TextValue("the receiver 'this'"), new EnumValue(ThisTiers.Display(provided)));
    }

    // A plain owned value's Drop() consumes nothing, but a with scope still runs it when it ends, so an explicit one on the
    // installed value, or through a lease of it, would release it twice.
    private Place? DroppedInstalled(State state, Place held)
    {
        return InstalledHit(state, held) ?? locals.ContextLenders(held.Root).Prepend(held.Root).Select(lender => LocalOwnership.IsClauseLease(lender) ? Place.Of(lender) : InstalledHit(state, Place.Of(lender)))
            .FirstOrDefault(installed => installed is not null);
    }

    private void JudgeReceiver(State state, InvocationExpression invocation, Expression receiver, Place held)
    {
        if(invocation.Method is not { } method)
        {
            return;
        }

        if((IsDrop(invocation) || method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false } ? DroppedInstalled(state, held) : null) is { } installed)
        {
            RefuseInstalledConsumption(installed, receiver, "drop");
            return;
        }

        if(IsDrop(invocation) && LoanAccess(state, held) is { } loanKind)
        {
            RefuseLoanConsumption(held, receiver, "drop", loanKind);
            return;
        }

        if(tiers.Required(method) >= ThisTier.Borrowed && !Consumes(invocation) && InstalledUnder(state, held, itself: false, tiers.FieldUses(method)) is { } written)
        {
            RefuseInstalledConsumption(written, receiver, "change");
            return;
        }

        if(tiers.Required(method) >= ThisTier.Borrowed && Lent(state, held, Action.Write, evaluated: true) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, receiver.Node, [receiver], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)),
                Reading(state, lent, receiver, FlowGraphs.Shared.Reads.InstalledThrough(method)));
        }
        else if(Consumes(invocation) && Tracked(held))
        {
            JudgeAction(state, held, receiver, Action.Move);
        }
        else if(StateOf(state, held) == Held.Live || !JudgeFieldUses(state, invocation, method, receiver, held))
        {
            JudgeCalleeWrites(invocation, method, receiver, held);
        }
    }

    private bool JudgeFieldUses(State state, InvocationExpression invocation, Method method, Expression receiver, Place held)
    {
        foreach(var (field, use) in tiers.FieldUses(method))
        {
            if(!Place.Holds(field, held.Type))
            {
                continue;
            }

            if(Unavailable(state, held.Child(field), use) is var (lent, current))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldStateCall, invocation.Node, [invocation, receiver],
                    new NameValue(method.Name), new NameValue(held.Display), new EnumValue(use.HasFlag(FieldUse.Writes) ? "writes" : "reads"), new NameValue(lent.RelativeTo(held)), new EnumValue(Describe(current)));
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The state of a field that a member's use of it meets. A use that replaces the field's value ends everything inside it,
    /// so a loan of anything below the field blocks it, as it blocks a direct store of the field; a write in place below it
    /// ends no owned value there.
    /// </summary>
    private (Place Lent, Held Held)? Unavailable(State state, Place child, FieldUse use)
    {
        var current = StateOf(state, child);
        if(current is Held.Moved or Held.Borrowed || (use.HasFlag(FieldUse.Writes) && current is Held.Frozen or Held.Copied))
        {
            return (child, current);
        }

        return use.HasFlag(FieldUse.Replaces) ? Blocking(state, child, Action.Write) : null;
    }
}