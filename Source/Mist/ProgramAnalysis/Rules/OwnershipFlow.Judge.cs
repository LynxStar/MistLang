using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
            return;
        }

        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: Expression read } when Place.Of(read) is { } place:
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
                foreach(var source in LocalOwnership.Sources(initializer))
                {
                    if(LeaseOf(declaration.Local) is { } lease)
                    {
                        JudgeAction(state, source, initializer, lease switch { Lease.Borrowed => Action.Borrow, Lease.Frozen => Action.Freeze, _ => Action.View });
                    }
                    else if(declaration.Local.IsRef)
                    {
                        JudgeAction(state, source, initializer, Action.View);
                    }
                    else if(Tracked(source) && MovesInto(declaration.Local, source))
                    {
                        JudgeAction(state, source, initializer, Action.Move);
                        JudgeShared(state, initializer, $"owned binding '{declaration.Local.Name}'", declaration.Local.Ownership == OwnershipKind.Owned);
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } assignment }:
                JudgeAssignment(state, assignment);
                break;

            // A coalescing assignment stores on its absent branch only, which is where the builder puts this step.
            // A local target moves nothing there, so only a store into other storage is judged: a field named
            // outright here, and one a ref local stands for in the case after.
            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: true, Target: not LocalReferenceExpression } coalescing }:
                JudgeWrite(state, coalescing.Target, coalescing.Value);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: true, Target: LocalReferenceExpression alias } coalescing }
                when RefusedAliasStore(alias, coalescing.Value) is { } aliased:
                JudgeNonOwningFieldStore(coalescing.Value, aliased);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression { Target: LocalReferenceExpression target } }
                when Place.Of(target) is { } read:
                JudgeRead(state, target, read);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                JudgeWrite(state, compound.Target, compound);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } value, IsRef: false } }:
                foreach(var returned in LocalOwnership.Sources(value))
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

                if(owning is not null && SharedThrough(state, value) is { } kept)
                {
                    context.Report(ProgramAnalysisDiagnostics.OwnedReturnNotOwned, value.Node, [value], new NameValue(owning.Name), new NameValue(kept.Reason));
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression invocation }:
                var call = CallScope(state);

                if(ThisTiers.ReceiverOf(invocation) is { } receiver)
                {
                    foreach(var held in LocalOwnership.Sources(receiver))
                    {
                        JudgeReceiver(state, invocation, receiver, held);
                        call = Tracked(held) ? Hold(call, held, receiver, ReceiverAction(invocation)) : call;
                    }
                }

                JudgeArguments(state, call, invocation.Arguments, invocation.Parameters);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: NewExpression creation }:
                JudgeArguments(state, CallScope(state), creation.Arguments, creation.Constructor?.ParametersList);
                break;

            case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false } entry }:
                if(entry.Add is { } add)
                {
                    JudgeArguments(state, CallScope(state), [entry.Value], add.ParametersList);
                }
                else if(OwnedProvenance.OwnershipOf(entry.Member) == OwnershipKind.Owned)
                {
                    foreach(var source in LocalOwnership.Sources(entry.Value).Where(Tracked))
                    {
                        JudgeAction(state, source, entry.Value, Action.Move);
                    }
                }
                else if(entry.Member is FieldResult { Field: var field })
                {
                    JudgeNonOwningFieldStore(entry.Value, field);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: ReplaceExpression { IsTake: false } replace }:
                foreach(var source in LocalOwnership.Sources(replace.Value).Where(Tracked))
                {
                    JudgeAction(state, source, replace.Value, Action.Move);
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: ArrayLiteralExpression literal }:
                foreach(var element in literal.Elements)
                {
                    foreach(var source in LocalOwnership.Sources(element).Where(source => Tracked(source) && !CopiesStruct(source)))
                    {
                        JudgeAction(state, source, element, Action.Move);
                    }
                }

                break;

            case { Kind: FlowStepKind.Evaluate, Node: LambdaExpression or AsyncBlockExpression or LocalFunctionStatement } when graph.Nested.TryGetValue(step.Node, out var nested):
                new OwnershipFlow(context, tiers, declaringBlocks, scopes, parents, owning: null, locals, ownedReceiver, Captures.Of(step.Node)?.Own ?? own).Judge(nested, state);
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
            if(!state.Complained.Contains(place))
            {
                context.Report(ProgramAnalysisDiagnostics.LeaseViolation, read.Node, [read], new NameValue(place.Display), new EnumValue("access"), new EnumValue("borrowed"));
            }
        }
        else if(Whole(read) && !Consumed(read))
        {
            JudgeComposite(state, place, read, Action.Read);
        }
    }

    private void JudgeAssignment(State state, AssignmentExpression assignment)
    {
        foreach(var (target, value) in Deconstructions.Pairs(assignment))
        {
            if(target is LocalReferenceExpression written)
            {
                if(RefusedAliasStore(written, value) is { } aliased)
                {
                    JudgeNonOwningFieldStore(value, aliased);
                    continue;
                }

                foreach(var moved in LocalOwnership.Sources(value).Where(source => Tracked(source) && MovesInto(written.Local, source)))
                {
                    JudgeAction(state, moved, value, Action.Move);
                    JudgeShared(state, value, $"owned binding '{written.Local.Name}'", written.Local.Ownership == OwnershipKind.Owned);
                }

                continue;
            }

            JudgeWrite(state, target, value);
        }
    }

    private void JudgeWrite(State state, Expression target, Expression value)
    {
        if(LocalStoragePath.Of(target) is { Receiver: not null } storage && state.Moved.ContainsKey(Place.Of(storage.Local)))
        {
            JudgeRead(state, target, Place.Of(storage.Local));
        }

        if(Place.Of(target) is { } slot)
        {
            JudgeAction(state, slot, target, Action.Write, evaluated: false);
        }
        else if(target is MemberAccessExpression { Receiver: var receiver } && Place.Nearest(receiver) is { } holder
            && Lent(state, holder, Action.Write, evaluated: true) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, receiver.Node, [receiver], new NameValue(lent.Display), new EnumValue("mutate"), new EnumValue(Display(kind)));
        }

        if(ThisTiers.OwnedSlot(target) is { } destination)
        {
            foreach(var stored in LocalOwnership.Sources(value).Where(Tracked))
            {
                JudgeAction(state, stored, value, Action.Move);
                JudgeShared(state, value, destination, owned: true);
            }
        }
        else if((target switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            _ => null,
        }) is { } field)
        {
            JudgeNonOwningFieldStore(value, field);
        }
    }

    private void JudgeArguments(State state, State call, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        for(var i = 0; i < arguments.Count && parameters is not null && i < parameters.Count; i++)
        {
            var taken = CallAction(arguments[i], parameters[i]);
            var places = LocalOwnership.Sources(arguments[i]).Where(Tracked).ToList();

            foreach(var place in places)
            {
                if(taken is { } action && RefusedInCall(call, place, arguments[i], action))
                {
                    continue;
                }

                var modifier = parameters[i].Modifier;

                if(!modifier.IsRef && modifier.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                    && InstalledHit(state, place) is { } installed)
                {
                    RefuseInstalledConsumption(installed, arguments[i], "pass");
                }
                else if(!modifier.IsRef && modifier.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                    && LoanAccess(state, place) is { } loanKind)
                {
                    RefuseLoanConsumption(place, arguments[i], "pass", loanKind);
                }
                else if(!modifier.IsRef && ConsumesResultArgument(arguments[i], parameters[i]))
                {
                    JudgeAction(state, place, arguments[i], Action.Move);
                    JudgeShared(state, arguments[i], $"owned parameter '{parameters[i].Name}'", owned: true);
                }
            }

            if(taken is { } held)
            {
                call = places.Aggregate(call, (current, place) => Hold(current, place, arguments[i], held));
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
        else if(method.DeclaredThisTier == ThisTier.Owned && Tracked(held))
        {
            JudgeAction(state, held, receiver, Action.Move);
            JudgeShared(state, receiver, $"the receiver of '{method.Name}', which it takes owned", owned: true);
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
            if(!Place.Holds(field))
            {
                continue;
            }

            var child = held.Child(field);
            var current = StateOf(state, child);
            var refused = current switch
            {
                Held.Moved or Held.Borrowed => true,
                Held.Frozen => use.HasFlag(FieldUse.Writes),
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
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue(Verb(action)), new EnumValue(Display(kind)));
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
        return place.AncestorsAndSelf().FirstOrDefault(candidate =>
            ValuesOf(state.Values, candidate).Any(value =>
                (value is LocalVariable { IsContextBound: true } contextLocal
                    && OwnershipAnalyzer.Substructural(contextLocal.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
                || state.Installed.Values.Any(installed => installed.Contains(value))));
    }

    private void JudgeComposite(State state, Place place, Expression at, Action action)
    {
        if(Blocking(state, place, action) is var (child, held))
        {
            context.Report(ProgramAnalysisDiagnostics.CompositeState, at.Node, [at], new EnumValue(Verb(action)), new NameValue(place.Display), new NameValue(child.RelativeTo(place)), new EnumValue(Describe(held)));
        }
    }

    private void JudgeShared(State state, Expression source, string destination, bool owned)
    {
        if(owned && SharedThrough(state, source) is { } kept)
        {
            context.Report(ProgramAnalysisDiagnostics.OwnedSourceNotOwned, source.Node, [source], new NameValue(destination), new NameValue(kept.Reason));
        }
    }

    private static Kept? SharedThrough(State state, Expression source)
    {
        if(Place.Of(OwnershipAnalyzer.Unwrapped(source)) is not { } place || !state.Shared.TryGetValue(place.Root, out var kept))
        {
            return null;
        }

        return place.IsRoot || kept.Field is null || kept.Field == place.Path[0].Name ? kept : null;
    }

    private (Place Lent, Lease Kind)? Lent(State state, Place place, Action action, bool evaluated)
    {
        foreach(var candidate in place.AncestorsAndSelf())
        {
            foreach(var (lender, kind, _) in Loans(state, candidate))
            {
                if(lender.Equals(candidate) && Forbids(kind, action, self: candidate.Equals(place) && !evaluated))
                {
                    return (candidate, kind);
                }
            }
        }

        return null;
    }

    private static bool Forbids(Lease kind, Action action, bool self)
    {
        return kind switch
        {
            Lease.Frozen => action is Action.Write or Action.Borrow or Action.Move,
            Lease.ReadonlyRef or Lease.Ref => action is Action.Borrow or Action.Move,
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

            worst = Prefer(worst, place, lender, kind switch { Lease.Borrowed => Held.Borrowed, Lease.Frozen => Held.Frozen, _ => Held.ReadonlyRef }, action);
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

    private static bool Blocks(Held held, Action action)
    {
        return held switch
        {
            Held.Moved => action != Action.Write,
            Held.Borrowed => true,
            Held.Frozen => action is Action.Write or Action.Borrow or Action.Move,
            Held.ReadonlyRef => action is Action.Borrow or Action.Move,
            _ => false,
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
                var lent = kind switch { Lease.Borrowed => Held.Borrowed, Lease.Frozen => Held.Frozen, _ => Held.ReadonlyRef };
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
            InvocationExpression invocation => TakesOwned(invocation.Arguments, invocation.Parameters, read),
            NewExpression creation => TakesOwned(creation.Arguments, creation.Constructor?.ParametersList, read),
            _ => false,
        };
    }

    private static bool TakesOwned(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Expression read)
    {
        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(ReferenceEquals(arguments[i], read))
            {
                return parameters[i].Modifier.Ownership == OwnershipKind.Owned;
            }
        }

        return false;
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
            _ => "move",
        };
    }

    private static string Display(Lease kind)
    {
        return kind switch
        {
            Lease.Frozen => "frozen",
            Lease.ReadonlyRef => "readonly ref",
            Lease.Ref => "ref",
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
            _ => "lent readonly ref",
        };
    }
}