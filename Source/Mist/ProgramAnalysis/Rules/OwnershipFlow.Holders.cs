using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A holder whose owned field is lent can still be reached whole: lending it mutably to a call could replace that field
/// under its lease, so it is judged against the holder's lent fields as a write of the holder is, and a setter run on it
/// is judged by the fields its accessor writes, as a call is by its member's. A <c>with</c> binding over an owned field
/// of a holder the flow holds leases that field for the block, as a local naming it does.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private void JudgeHolderLends(State state, object call)
    {
        JudgeHolderPairs(state, CallArguments.Of(call, OwnedSlots.Clones) ?? []);
        JudgeHolderPairs(Live(state), FlowGraphs.Shared.Reads.ArgumentsOf(call));

        if(call is InvocationExpression invocation)
        {
            JudgeLenderUses(state, invocation);
        }
    }

    private void JudgeHolderPairs(State state, IReadOnlyList<CallArgument> pairs)
    {
        foreach(var (argument, parameter, modifier) in pairs)
        {
            if(CallAction(argument, modifier) is not (Action.Borrow or Action.Write) || (ThisTiers.IsValue(argument.Type) && !LendingConvention.PassesLocation(parameter)))
            {
                continue;
            }

            foreach(var holder in MovedSources(argument).Where(Stateful))
            {
                JudgeComposite(state, holder, argument, CallAction(argument, modifier)!.Value);
                if(Blocking(state, holder, CallAction(argument, modifier)!.Value) is null)
                {
                    JudgeLenders(state, holder, argument, CallAction(argument, modifier)!.Value);
                }
            }
        }
    }

    private void JudgeSetterWrite(State state, Expression target, Place? holder, Expression? at)
    {
        if(Setter(target) is not { } setter || holder is null || at is null || !OwnedSlots.IsOwnedValue(holder.Type) || ForeignMembers.Is(setter))
        {
            return;
        }

        if(InstalledUnder(state, holder, itself: false, tiers.SetterUses(setter)) is { } installed)
        {
            RefuseInstalledConsumption(installed, at, "change");
            return;
        }

        foreach(var (field, use) in tiers.SetterUses(setter))
        {
            if(!use.HasFlag(FieldUse.Writes) || !Place.Holds(field, holder.Type))
            {
                continue;
            }

            if(Unavailable(state, holder.Child(field), use) is var (lent, current))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldStateCall, at.Node, [at],
                    new NameValue(setter is Property property ? property.Name : "this[]"), new NameValue(holder.Display), new EnumValue("writes"), new NameValue(lent.RelativeTo(holder)),
                    new EnumValue(Describe(current)));
                return;
            }
        }
    }

    private static object? Setter(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } property } } => property,
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } property } => property,
            ExtensionPropertyAccessExpression { Property: { Setter: not null } property } => property,
            IndexExpression { Indexer: { Setter: not null } indexer } => indexer,
            _ => null,
        };
    }

    private static Expression? SetterHolder(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Receiver: var receiver } => receiver,
            ExtensionPropertyAccessExpression { Receiver: var receiver } => receiver,
            IndexExpression { Indexer: { } indexer, Receiver: var receiver } when !ForeignMembers.Is(indexer) => receiver,
            _ => null,
        };
    }

    private Lease? BindingLease(WithBlockStatement scope, LocalVariable binding)
    {
        if(Takes(scope, binding) || !OwnedSlots.IsOwnedValue(binding.Type) || !MovedSources(scope.Value).Where(Stateful).Any(place => !place.IsRoot))
        {
            return null;
        }

        return locals.Of(binding) switch
        {
            ThisTier.Borrowed => Lease.Borrowed,
            ThisTier.Frozen => Lease.Frozen,
            ThisTier.ReadonlyRef => Lease.Copied,
            _ => null,
        };
    }

    private State LeaseBinding(State state, WithBlockStatement scope, LocalVariable binding)
    {
        return BindingLease(scope, binding) is { } lease
            ? state with { Leases = state.Leases.SetItem(binding, MovedSources(scope.Value).Where(Stateful).SelectMany(source => ValuesOf(state.Values, source).Select(value => new Loan(source, lease, value))).ToImmutableHashSet()) }
            : state;
    }

    private void JudgeBindingLease(State state, WithBlockStatement scope, LocalVariable binding)
    {
        if(BindingLease(scope, binding) is not { } lease)
        {
            return;
        }

        foreach(var source in MovedSources(scope.Value).Where(Stateful))
        {
            JudgeAction(state, source, scope.Value, Lending(lease));
        }
    }

    private State ReleaseBinding(State state, Block block)
    {
        return parents.GetValueOrDefault(block) is WithBlockStatement { Binding: { } binding } scope && ReferenceEquals(scope.Body, block)
            ? state with { Leases = state.Leases.Remove(binding) }
            : state;
    }
}