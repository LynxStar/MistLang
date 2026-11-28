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

            var inside = BodyWalker.DescendantsAndSelf(loop.Body).ToHashSet(ReferenceEqualityComparer.Instance);
            var state = loop.Latch.Steps.Aggregate(solution.At(loop.Latch), Transfer);

            foreach(var (place, move) in state.Moved)
            {
                if(move.Node is Expression { Node: { } at } expression && inside.Contains(expression)
                    && !(declaringBlocks.TryGetValue(place.Root, out var home) && inside.Contains(home)))
                {
                    context.Report(ProgramAnalysisDiagnostics.LoopMove, at, [expression], new NameValue(place.Display));
                }
            }
        }
    }

    private void Judge(FlowGraph graph, State state, FlowStep step)
    {
        JudgeEscapes(state, step);
        JudgeSteps(graph, state, step);
        JudgePins(state, step);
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
            if(!Refused(transfer))
            {
                JudgeAction(state, transferred, transfer, Action.Move);
            }

            return;
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: var operation } && CallArguments.IsOperatorCall(operation))
        {
            JudgeArguments(state, CallScope(state), operation);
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
                foreach(var source in MovedSources(initializer))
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
                JudgeWrite(state, compound.Target, compound);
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
                new OwnershipFlow(context, tiers, declaringBlocks, scopes, parents, owning: null, locals, self, Captures.Of(step.Node)?.Own ?? own, refused).Judge(nested, state);
                break;
        }
    }

    private void JudgeRead(State state, Expression read, Place place)
    {
        if(state.Moved.TryGetValue(place, out var move))
        {
            if(!ReferenceEquals(move.Node, read) && !IsReceiverOf(move.Node, read))
            {
                context.Report(ProgramAnalysisDiagnostics.UseAfterMove, read.Node, [read], new NameValue(place.Display), new EnumValue(move.Dropped ? "dropped" : "moved"));
            }
        }
        else if(Has(state, place, Lease.Borrowed))
        {
            if(!Complained(state, place))
            {
                context.Report(ProgramAnalysisDiagnostics.LeaseViolation, read.Node, [read], new NameValue(place.Display), new EnumValue("access"), new EnumValue("borrowed"));
            }
        }
        else if(Whole(read) && !Consumed(read))
        {
            JudgeComposite(state, place, read, Action.Read);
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
        else if(Has(state, place, Lease.Borrowed) && !state.Complained.Contains(place))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(place.Display), new EnumValue("access"), new EnumValue("borrowed"));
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

        var (written, at) = target is MemberAccessExpression { Receiver: var receiver } && Place.Nearest(receiver, self) is { } holder ? (holder, receiver)
            : implicitSelf is not null ? (implicitSelf, target) : (null, null);

        if(PlaceOf(target) is { } slot)
        {
            JudgeAction(state, slot, target, Action.Write, evaluated: false);
        }
        else if(written is not null && at is not null && Lent(state, written, Action.Write, evaluated: true) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)));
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
        var pairs = CallArguments.Of(node, OwnedSlots.Clones) ?? [];

        foreach(var operand in ConsumedSpreads(node, pairs))
        {
            call = JudgeMoves(state, call, operand, into: null);
        }

        foreach(var (argument, _, modifier) in pairs)
        {
            var taken = CallAction(argument, modifier);

            if(taken is { } lending && RequiresLive(lending))
            {
                call = JudgeSlotBorrow(state, call, argument, TakesContext(node));
                continue;
            }

            var places = MovedSources(argument).Where(Stateful).ToList();

            if(taken == Action.Write && places.Count == 0)
            {
                JudgeHolderWrite(state, call, argument);
            }

            call = taken is Action.Write or Action.View && places.Count == 0 ? HoldInside(call, argument, taken.Value) : call;

            foreach(var place in places)
            {
                if(taken is { } action && RefusedInCall(call, place, argument, action))
                {
                    _ = refusedInCall.Add(argument);
                    continue;
                }

                if(!Tracked(place))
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

    private void JudgeReceiver(State state, InvocationExpression invocation, Expression receiver, Place held)
    {
        if(invocation.Method is not { } method)
        {
            return;
        }

        if(IsDrop(invocation) && InstalledHit(state, held) is { } installed)
        {
            RefuseInstalledConsumption(installed, receiver, "drop");
            return;
        }

        if(IsDrop(invocation) && LoanAccess(state, held) is { } loanKind)
        {
            RefuseLoanConsumption(held, receiver, "drop", loanKind);
            return;
        }

        if(tiers.Required(method) >= ThisTier.Borrowed && Lent(state, held, Action.Write, evaluated: true) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, receiver.Node, [receiver], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)));
        }
        else if(Consumes(invocation) && Tracked(held))
        {
            JudgeAction(state, held, receiver, Action.Move);
        }
        else if(StateOf(state, held) != Held.Live)
        {
            JudgeFieldUses(state, invocation, method, receiver, held);
        }
    }

    private void JudgeFieldUses(State state, InvocationExpression invocation, Method method, Expression receiver, Place held)
    {
        foreach(var (field, use) in tiers.FieldUses(method))
        {
            if(!Place.Holds(field, held.Type))
            {
                continue;
            }

            var child = held.Child(field);
            var current = StateOf(state, child);
            var refused = current switch
            {
                Held.Moved or Held.Borrowed => true,
                Held.Frozen or Held.Copied => use.HasFlag(FieldUse.Writes),
                _ => false,
            };

            if(refused)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldStateCall, invocation.Node, [invocation, receiver],
                    new NameValue(method.Name), new NameValue(held.Display), new EnumValue(use.HasFlag(FieldUse.Writes) ? "writes" : "reads"), new NameValue(field.Name), new EnumValue(Describe(current)));
                return;
            }
        }
    }

    private void JudgeAction(State state, Place place, Expression at, Action action, bool evaluated = true)
    {
        if(action == Action.Move && place.AncestorsAndSelf().FirstOrDefault(state.Moved.ContainsKey) is { } gone && !ReferenceEquals(state.Moved[gone].Node, at))
        {
            context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(gone.Display), new EnumValue(state.Moved[gone].Dropped ? "dropped" : "moved"));
            return;
        }

        if(action == Action.Move && InstalledHit(state, place) is { } installed)
        {
            RefuseInstalledConsumption(installed, at, "move");
            return;
        }

        if(action == Action.Move && LoanAccess(state, place) is { } loanKind)
        {
            RefuseLoanConsumption(place, at, "move", loanKind);
            return;
        }

        if(Lent(state, place, action, evaluated) is var (lent, kind))
        {
            if(kind != Lease.Borrowed || !Complained(state, place))
            {
                context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue(Verb(action)), new EnumValue(Display(kind)));
            }

            return;
        }

        JudgeComposite(state, place, at, action);
    }

    private void RefuseInstalledConsumption(Place installed, Expression at, string action)
    {
        context.Report(ProgramAnalysisDiagnostics.InstalledValueConsumed, at.Node, [at], new EnumValue(action), new NameValue(installed.Display));
    }

    private Place? InstalledHit(State state, Place place)
    {
        return place.AncestorsAndSelf().FirstOrDefault(candidate => Installed(state, candidate));
    }

    private bool Installed(State state, Place candidate)
    {
        return ValuesOf(state.Values, candidate).Any(value =>
            (value is LocalVariable { IsContextBound: true } contextLocal
                && OwnershipAnalyzer.Substructural(contextLocal.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
            || state.Installed.Values.Any(installed => installed.Contains(value)));
    }

    private void JudgeComposite(State state, Place place, Expression at, Action action)
    {
        if(Blocking(state, place, action) is var (child, held))
        {
            context.Report(ProgramAnalysisDiagnostics.CompositeState, at.Node, [at], new EnumValue(Verb(action)), new NameValue(place.Display), new NameValue(child.RelativeTo(place)), new EnumValue(Describe(held)));
        }
    }

    private (Place Lent, Lease Kind)? Lent(State state, Place place, Action action, bool evaluated)
    {
        foreach(var candidate in place.AncestorsAndSelf())
        {
            var values = ValuesOf(state.Values, candidate);

            foreach(var (recipient, loans) in state.Leases)
            {
                if(place.Via.Contains(recipient))
                {
                    continue;
                }

                foreach(var loan in loans)
                {
                    if(loan.Lender.Equals(candidate) && (loan.Kind is Lease.ReadonlyRef or Lease.Ref || values.Contains(loan.Value))
                        && Forbids(loan.Kind, action, self: candidate.Equals(place) && !evaluated, loan.Interior))
                    {
                        return (candidate, loan.Kind);
                    }
                }
            }
        }

        return null;
    }

    internal static bool Forbids(Lease kind, Action action, bool self, bool interior = false)
    {
        return kind switch
        {
            Lease.Slot => action != Action.Read,
            Lease.Ref when action == Action.SlotBorrow => false,
            _ when RequiresLive(action) => true,
            _ when interior && self && action == Action.Write => true,
            Lease.Frozen => action is Action.Write or Action.Borrow or Action.Move,
            Lease.ReadonlyRef or Lease.Ref => action is Action.Borrow or Action.Move,
            Lease.Copied => action is Action.Borrow or Action.Move || (self && action == Action.Write),
            _ => self && action == Action.Write,
        };
    }

    private (Place Child, Held Held)? Blocking(State state, Place place, Action action)
    {
        (Place Child, Held Held)? worst = null;

        foreach(var (child, _) in state.Moved)
        {
            worst = Prefer(worst, place, child, Held.Moved, action);
        }

        foreach(var (lender, kind, value) in state.Leases.Values.SelectMany(loans => loans))
        {
            if(kind is not (Lease.ReadonlyRef or Lease.Ref) && !ValuesOf(state.Values, lender).Contains(value))
            {
                continue;
            }

            worst = Prefer(worst, place, lender, Lent(kind), action);
        }

        return worst;
    }

    private static (Place, Held)? Prefer((Place Child, Held Held)? worst, Place place, Place child, Held held, Action action)
    {
        if(!place.IsAncestorOf(child) || !Blocks(held, action) || (worst is var (_, known) && known >= held))
        {
            return worst;
        }

        return (child, held);
    }

    internal static bool Blocks(Held held, Action action)
    {
        return held switch
        {
            _ when RequiresLive(action) => held != Held.Live,
            Held.Moved => action != Action.Write,
            Held.Borrowed => true,
            Held.Frozen or Held.Copied or Held.ReadonlyRef or Held.Ref => action is Action.Write or Action.Borrow or Action.Move,
            _ => false,
        };
    }

    private static Held Lent(Lease kind)
    {
        return kind switch
        {
            Lease.Borrowed or Lease.Slot => Held.Borrowed,
            Lease.Frozen => Held.Frozen,
            Lease.Copied => Held.Copied,
            Lease.Ref => Held.Ref,
            _ => Held.ReadonlyRef,
        };
    }

    private Held StateOf(State state, Place place)
    {
        var held = Held.Live;

        foreach(var (moved, _) in state.Moved)
        {
            if(moved.Equals(place) || place.IsAncestorOf(moved))
            {
                held = Held.Moved;
            }
        }

        foreach(var (lender, kind, value) in state.Leases.Values.SelectMany(loans => loans))
        {
            if((lender.Equals(place) || place.IsAncestorOf(lender)) && (kind is Lease.ReadonlyRef or Lease.Ref || ValuesOf(state.Values, lender).Contains(value)))
            {
                var lent = Lent(kind);
                held = lent > held ? lent : held;
            }
        }

        return held;
    }

    private bool Whole(Expression read)
    {
        return !(parents.TryGetValue(read, out var parent) && parent switch
        {
            MemberAccessExpression access => ReferenceEquals(access.Receiver, read),
            FunctionReferenceExpression function => ReferenceEquals(function.Receiver, read),
            MethodGroupExpression group => ReferenceEquals(group.Receiver, read),
            IndexExpression index => ReferenceEquals(index.Receiver, read),
            ExtensionPropertyAccessExpression extension => ReferenceEquals(extension.Receiver, read),
            _ => false,
        });
    }

    private bool Consumed(Expression read)
    {
        return parents.TryGetValue(read, out var parent) && parent switch
        {
            LocalDeclarationStatement declaration => ReferenceEquals(declaration.Initializer, read),
            AssignmentExpression assignment => ReferenceEquals(assignment.Value, read)
                && (assignment.Target is LocalReferenceExpression || ThisTiers.OwnedSlot(assignment.Target) is not null),
            var call => TakesOwned(call, read),
        };
    }

    private static bool TakesOwned(object call, Expression read)
    {
        return CallArguments.Of(call, OwnedSlots.Clones)?.FirstOrDefault(pair => ReferenceEquals(pair.Argument, read)) is { Taken.Ownership: OwnershipKind.Owned };
    }

    private static OwnershipKind Honoured(LocalVariable local)
    {
        return DeclarationTiers.Honoured(local, OwnedSlots.Clones);
    }

    private static bool IsReceiverOf(object move, Expression read)
    {
        return move is InvocationExpression invocation && ReferenceEquals(ThisTiers.ReceiverOf(invocation), read);
    }

    private static string Verb(Action action)
    {
        return action switch
        {
            Action.Read => "read",
            Action.Write => "mutate",
            Action.View => "view",
            Action.Freeze => "freeze",
            Action.Borrow => "borrow",
            Action.SlotBorrow => "lend the slot of",
            Action.Exchange => "exchange",
            _ => "move",
        };
    }

    private static string Display(Lease kind)
    {
        return kind switch
        {
            Lease.Frozen => "frozen",
            Lease.ReadonlyRef or Lease.Copied => "readonly ref",
            Lease.Ref => "ref",
            Lease.Slot => "borrowed ref",
            _ => "borrowed",
        };
    }

    private static string Describe(Held held)
    {
        return held switch
        {
            Held.Moved => "moved",
            Held.Borrowed => "lent borrowed",
            Held.Frozen => "lent frozen",
            Held.Ref => "lent ref",
            _ => "lent readonly ref",
        };
    }
}