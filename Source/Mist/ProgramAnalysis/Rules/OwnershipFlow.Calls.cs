using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class OwnershipFlow
{
    // A call keeps every lease and move its operands take until it returns, so each operand meets what the
    // earlier ones in the same call left. What the binding owed before the call is judged by the other checks.
    private static State CallScope(State state)
    {
        return state with { Moved = Nothing.Moved, Leases = Nothing.Leases };
    }

    private State Hold(State call, Place place, Expression at, Action action)
    {
        if(action == Action.Move)
        {
            return call with { Moved = call.Moved.SetItem(place, new Moved(at, Dropped: false)) };
        }

        Lease? lease = action switch
        {
            Action.Borrow => Lease.Borrowed,
            Action.Freeze => Lease.Frozen,
            Action.View => Lease.ReadonlyRef,
            Action.Write => Lease.Ref,
            Action.SlotBorrow => Lease.Slot,
            _ => null,
        };

        if(lease is not { } kind)
        {
            return call;
        }

        var reading = FlowGraphs.Shared.Reads.ReadOf(at);
        var loans = ValuesOf(call.Values, place).Select(value => new Loan(place, kind, value) { Reading = reading });
        var held = call.Leases.TryGetValue(place.Root, out var prior) ? prior : [];
        return call with { Leases = call.Leases.SetItem(place.Root, held.Union(loans)) };
    }

    private bool RefusedInCall(State call, Place place, Expression at, Action action)
    {
        if(place.AncestorsAndSelf().FirstOrDefault(call.Moved.ContainsKey) is { } moved)
        {
            context.Report(ProgramAnalysisDiagnostics.UseAfterMove, at.Node, [at], new NameValue(moved.Display), new EnumValue("moved"));
            return true;
        }

        if(place.AncestorsAndSelf().FirstOrDefault(candidate => Has(call, candidate, Lease.Borrowed)) is { } borrowed)
        {
            if(!Complained(call, borrowed))
            {
                context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(borrowed.Display), new EnumValue("access"), new EnumValue("borrowed"), Reading(call, borrowed, at));
            }

            return true;
        }

        if(Lent(call, place, action, evaluated: true) is var (lent, kind))
        {
            context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(lent.Display), new EnumValue(Verb(action)), new EnumValue(Display(kind)), Reading(call, lent, at));
            return true;
        }

        if(Blocking(call, place, action) is var (child, state))
        {
            if(composites.Add((at, place)))
            {
                context.Report(ProgramAnalysisDiagnostics.CompositeState, at.Node, [at], new EnumValue(Verb(action)), new NameValue(place.Display), new NameValue(child.RelativeTo(place)), new EnumValue(Describe(state)));
            }

            return true;
        }

        return false;
    }

    // The member through which a context read conflicts, named whichever side of the conflict it is on (ownership-v3 20.9).
    private static OptionalValue Reading(State? state, Place place, Expression at, ContextRead? installed = null)
    {
        return Reading(FlowGraphs.Shared.Reads.ReadOf(at) ?? (state is null ? null : AllLoans(state)
            .Where(loan => loan.Lender.Equals(place) || loan.Lender.IsAncestorOf(place) || place.IsAncestorOf(loan.Lender)).Select(loan => loan.Reading).OfType<ContextRead>().FirstOrDefault()) ?? installed);
    }

    private static OptionalValue Reading(ContextRead? read)
    {
        return new OptionalValue(SlotKind.Text, read is null ? null : new TextValue($"'{read.Through}' reads it from context as a {TypeDisplay.Mist(read.Key)}"));
    }

    internal static Action? CallAction(Expression argument, ParameterModifier taken)
    {
        return taken switch
        {
            { Direction: ByRefDirection.Out } => null,
            { IsRef: true, IsReadonly: true } => Action.View,
            { IsRef: true, Ownership: OwnershipKind.Borrowed } when OwnedSlots.IsOwnedValue(argument.Type) => Action.SlotBorrow,
            { IsRef: true } => Action.Write,
            { Ownership: OwnershipKind.Borrowed } => Action.Borrow,
            { Ownership: OwnershipKind.Frozen } => Action.Freeze,
            _ when ConsumesResultArgument(argument, taken) => Action.Move,
            _ => Action.Read,
        };
    }

    internal static Action ReceiverAction(InvocationExpression invocation, ThisTiers tiers)
    {
        if(invocation.Method is not { } method)
        {
            return Action.Read;
        }

        if(Consumes(invocation, tiers))
        {
            return Action.Move;
        }

        return tiers.Required(method) switch
        {
            ThisTier.Borrowed => Action.Borrow,
            ThisTier.Frozen => Action.Freeze,
            _ => Action.View,
        };
    }

    internal static bool Consumes(InvocationExpression invocation, ThisTiers tiers)
    {
        return invocation.Method is { } method && (tiers.Required(method) == ThisTier.Owned || IsDrop(invocation) || HandsOnThis(method));
    }

    /// <summary>
    /// A local function's this-tier is inferred like a member's, which does not count handing <c>this</c> to an owned
    /// parameter, so a call of one whose body does so, or calls a local function that does, moves <c>this</c> by reading the body.
    /// </summary>
    internal static bool HandsOnThis(Method method)
    {
        return HandsOnThis(method, new HashSet<Method>(ReferenceEqualityComparer.Instance));
    }

    private static bool HandsOnThis(Method method, HashSet<Method> visiting)
    {
        return method is { DeclaringType: null, DeclaringBlock: null, Body: { } body } && visiting.Add(method) && BodyWalker.DescendantsAndSelf(body).Any(node =>
            (CallArguments.Of(node, OwnedSlots.Clones) ?? []).Any(pair => pair.Taken is { Ownership: OwnershipKind.Owned, IsRef: false } && OwnershipAnalyzer.Unwrapped(pair.Argument) switch
            {
                ThisExpression => true,
                CloneExpression clone => LocalOwnership.IsElided(clone) && OwnershipAnalyzer.Unwrapped(clone.Source) is ThisExpression,
                _ => false,
            })
            || (node is InvocationExpression { Receiver: MethodReferenceExpression, Method: { } callee } && HandsOnThis(callee, visiting)));
    }

    private bool Consumes(InvocationExpression invocation)
    {
        return Consumes(invocation, tiers);
    }

    private IReadOnlyList<Place> ReceiverPlaces(InvocationExpression invocation)
    {
        if(ThisTiers.ReceiverOf(invocation) is { } receiver)
        {
            return [.. MovedSources(receiver)];
        }

        return self is not null && CallOperands.OnThis(invocation) ? [Place.Of(self)] : [];
    }

    private Place? ImplicitSelf(FlowStep step)
    {
        return self is not null && step is { Kind: FlowStepKind.Evaluate, Node: var node } && node switch
        {
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } => true,
            PropertyReferenceExpression { Property.Modifiers.IsStatic: false } => true,
            InvocationExpression invocation => CallOperands.OnThis(invocation),
            _ => false,
        } ? Place.Of(self) : null;
    }
}