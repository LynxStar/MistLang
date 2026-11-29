using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class OwnershipFlow
{
    private readonly HashSet<LocalVariable> refusedLeases = new(ReferenceEqualityComparer.Instance);

    private void JudgeAction(State state, Place place, Expression at, Action action, bool evaluated = true, bool stored = false)
    {
        if(action != Action.Move || !ThroughLease(place))
        {
            _ = Refuses(state, place, at, action, evaluated, stored);
        }
    }

    private void JudgeLending(State state, LocalVariable lease, Place source, Expression at, Action action)
    {
        if(Refuses(state, source, at, action))
        {
            _ = refusedLeases.Add(lease);
        }
    }

    private bool ThroughRefusedLease(Place place)
    {
        return place.Via.Any(refusedLeases.Contains) || refusedLeases.Contains(place.Root);
    }

    private bool Refuses(State state, Place place, Expression at, Action action, bool evaluated = true, bool stored = false)
    {
        if(action != Action.Move && ThroughRefusedLease(place))
        {
            return false;
        }

        if(action != Action.Move && JudgeReserved(state, place, at))
        {
            return true;
        }

        if(action == Action.Move && place.AncestorsAndSelf().FirstOrDefault(state.Moved.ContainsKey) is { } gone && !ReferenceEquals(state.Moved[gone].Node, at))
        {
            context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(gone.Display), new EnumValue(state.Moved[gone].Dropped ? "dropped" : "moved"));
            return true;
        }

        if(action == Action.Move && InstalledHit(state, place) is { } installed)
        {
            RefuseInstalledConsumption(installed, at, "move");
            return true;
        }

        if((action == Action.Borrow || (action == Action.Write && !ReadsOnly(place))) && InstalledUnder(state, place, itself: action == Action.Write && !place.IsRoot) is { } held)
        {
            RefuseInstalledConsumption(held, at, action == Action.Borrow ? "borrow" : held.Equals(place) ? "assign" : "replace");
            return true;
        }

        if(action == Action.Move && LoanAccess(state, place) is { } loanKind)
        {
            RefuseLoanConsumption(place, at, "move", loanKind);
            return true;
        }

        if(Lent(state, place, action, evaluated, stored) is var (lent, kind))
        {
            if(kind != Lease.Borrowed || !Complained(state, place))
            {
                context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue(Verb(action)), new EnumValue(Display(kind)));
            }

            return true;
        }

        return Composite(state, place, at, action) || JudgeGuardEnds(place, at, action);
    }

    private void RefuseInstalledConsumption(Place installed, Expression at, string action)
    {
        if(PlaceOf(at) is { } captured && CapturedByClosure(captured.Root, at))
        {
            return;
        }

        var holding = PlaceOf(at) is { } acted && acted.IsAncestorOf(installed);
        context.Report(
            ProgramAnalysisDiagnostics.InstalledValueConsumed, at.Node, [at], new EnumValue(holding ? $"{action} the holder of" : action), new NameValue(installed.Display),
            new TextValue(InstalledByCaller(installed.Root, at)
                ? "here: it is a context binding, which the caller's with scope installed and still owns, so this member cannot move, drop or replace it"
                : "once a with scope has taken it: the scope owns the installed value, keeps it live until it ends and then releases it"));
    }

    private bool InstalledByCaller(LocalVariable root, object at)
    {
        if(!root.IsContextBound)
        {
            return false;
        }

        for(var node = at; parents.TryGetValue(node, out var parent); node = parent)
        {
            if(parent is WithBlockStatement scope && (ReferenceEquals(scope.Binding, root)
                || (OwnershipAnalyzer.Unwrapped(scope.Value) is LocalReferenceExpression { Local: var installed } && ReferenceEquals(installed, root))))
            {
                return false;
            }
        }

        return true;
    }

    // A holder of an installed field is lent to the with scope too: consuming, replacing or borrowing the holder could
    // end the installed value while the scope still reads it. A field a lease binding holds is left to that lease's rules.
    private Place? InstalledHit(State state, Place place)
    {
        return place.AncestorsAndSelf().FirstOrDefault(candidate => Installed(state, candidate)) ?? InstalledUnder(state, place, itself: false);
    }

    private Place? InstalledUnder(State state, Place place, bool itself, IReadOnlyDictionary<Field, FieldUse>? writes = null)
    {
        return state.Values.Keys.Where(held => (itself && held.Equals(place)) || place.IsAncestorOf(held))
            .Where(held => writes is null || (writes.TryGetValue(held.Path[place.Path.Length], out var use) && use.HasFlag(FieldUse.Writes)))
            .OrderBy(held => held.Path.Length).ThenBy(held => held.Display, StringComparer.Ordinal)
            .FirstOrDefault(held => Installed(state, held) && !state.Leases.Values.Any(loans => loans.Any(loan => loan.Lender.Equals(held) || loan.Lender.IsAncestorOf(held) || held.IsAncestorOf(loan.Lender))));
    }

    private bool ReadsOnly(Place place)
    {
        return place.Via.Add(place.Root).Any(holder => NonOwningKind(holder) is "frozen" or "readonly ref");
    }

    private bool CapturedByClosure(LocalVariable root, object at)
    {
        var node = at;
        while(parents.TryGetValue(node, out var parent))
        {
            if(parent is LambdaExpression or LocalFunctionStatement)
            {
                return own is not null && !own.Contains(root) && !IsSelf(root) && EscapeAnalyzer.Refused(root, every: true);
            }

            if(parent is AsyncBlockExpression or AsyncExpression)
            {
                return false;
            }

            node = parent;
        }

        return false;
    }

    private bool Installed(State state, Place candidate)
    {
        return ValuesOf(state.Values, candidate).Any(value =>
            (value is LocalVariable { IsContextBound: true } contextLocal
                && OwnershipAnalyzer.Substructural(contextLocal.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
            || state.Installed.Values.Any(installed => installed.Contains(value)));
    }

    private readonly HashSet<(Expression, Place)> composites = [];

    private void JudgeComposite(State state, Place place, Expression at, Action action)
    {
        _ = Composite(state, place, at, action);
    }

    private bool Composite(State state, Place place, Expression at, Action action)
    {
        if(Blocking(state, place, action) is not var (child, held))
        {
            return false;
        }

        if(!composites.Add((at, place)))
        {
            return true;
        }

        context.Report(ProgramAnalysisDiagnostics.CompositeState, at.Node, [at], new EnumValue(Verb(action)), new NameValue(place.Display), new NameValue(child.RelativeTo(place)), new EnumValue(Describe(held)));
        return true;
    }

    /// <summary>
    /// The loan an action on a place meets. A <paramref name="stored"/> place is reached from its root through struct storage
    /// alone (<see cref="StoredInPlace"/>), so every ancestor holds it in its own storage and a write of it is a write of each.
    /// </summary>
    private (Place Lent, Lease Kind)? Lent(State state, Place place, Action action, bool evaluated, bool stored = false)
    {
        foreach(var candidate in place.AncestorsAndSelf())
        {
            var values = ValuesOf(state.Values, candidate);

            foreach(var loan in LoansOutside(state, place.Via))
            {
                if(loan.Lender.Equals(candidate) && (loan.Kind is Lease.ReadonlyRef or Lease.Ref || values.Contains(loan.Value))
                    && Forbids(loan.Kind, action, self: (stored || candidate.Equals(place)) && (!evaluated || loan is { Pending: true, Kind: Lease.Copied }), loan.Interior))
                {
                    return (candidate, loan.Kind);
                }
            }
        }

        return null;
    }

    private static bool StoredInPlace(Expression target)
    {
        return target is MemberAccessExpression && LocalStoragePath.Of(target) is { Receiver: not null };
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

        foreach(var (lender, kind, value) in AllLoans(state))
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

        foreach(var (lender, kind, value) in AllLoans(state))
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
            CloneExpression clone => !ReferenceEquals(locals.Effective(clone), clone) && Consumed(clone),
            SwapExpression => OwnedSlots.IsOwnedValue(read.Type),
            ReplaceExpression replace => ReferenceEquals(replace.Slot, read) && OwnedSlots.IsOwnedValue(read.Type),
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

    private static bool IsPendingCloneOf(object move, Expression read)
    {
        return move is CloneExpression { IsPending: true } clone && ReferenceEquals(clone.Source, read);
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