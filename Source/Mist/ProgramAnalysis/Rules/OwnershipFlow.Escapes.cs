using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Enforces <see cref="ProgramAnalysisDiagnostics.LentReferenceEscapes"/> (ownership-system Requirements 4.4, 5.2,
/// 6.2, 11 and 12.2 to 12.4); a closure capture and a local that outlives the binding keep it too. A bare <c>ref</c>
/// parameter carries no ownership, so neither its value nor a pass to one is judged here. Nothing is lent to a .NET
/// parameter: an owned value passed there is moved, so a lease is cloned or refused as for an owned parameter. A swap stores
/// no lease: each operand is an Owning_Slot whose own value moves (<see cref="ExchangeAnalyzer"/> refuses any other operand).
/// A lease stored in an Owning_Slot, a <c>borrowed ref</c> parameter and a ref local naming one included (<see cref="OwnedTargets"/>), is the
/// owned destination's clone or refusal (<see cref="OwnedDestinations"/>), not an escape.
/// </summary>
internal sealed partial class OwnershipFlow
{
    private void JudgeEscapes(State state, FlowStep step)
    {
        if(step.Kind != FlowStepKind.Evaluate)
        {
            return;
        }

        switch(step.Node)
        {
            case AssignmentExpression or ReplaceExpression:
                foreach(var (target, value) in step.Node is AssignmentExpression assignment ? Deconstructions.Pairs(assignment) : Exchanges.Stores(step.Node))
                {
                    if(OwnedBinding(target))
                    {
                        continue;
                    }

                    if(StoredIn(target, Aliased) is { } destination)
                    {
                        Escape(state, value, "store", destination);
                    }
                    else if(Written(target) is { } written)
                    {
                        Escape(state, value, "store", lent => Outlives(written, lent));
                    }
                }

                break;

            case ReturnStatement { Value: { } value, IsRef: false } returned when Returning(returned) is { } from:
                Escape(state, value, "return", from);
                break;

            case ArrayLiteralExpression literal:
                Escape(state, literal.Elements, "in an array");
                break;

            case AnonymousObjectExpression anonymous:
                Escape(state, anonymous.Values, "in an anonymous object");
                break;

            case LambdaExpression or LocalFunctionStatement or AsyncBlockExpression when Captures.Of(step.Node) is var (inner, inside):
                var closure = step.Node switch { LambdaExpression => "in a lambda", LocalFunctionStatement => "in a local function", _ => "in an async block" };
                foreach(var reference in inside.OfType<LocalReferenceExpression>()
                    .Where(reference => !inner.Contains(reference.Local) && EscapeAnalyzer.Why(reference.Local).Kind is null)
                    .DistinctBy(reference => reference.Local))
                {
                    Escape(state, reference, "capture", closure);
                }

                break;
        }
    }

    private void Escape(State state, IEnumerable<Expression> elements, string destination)
    {
        foreach(var element in elements)
        {
            Escape(state, element, "store", destination);
        }
    }

    private void Escape(State state, Expression value, string action, string destination)
    {
        Escape(state, value, action, _ => destination);
    }

    private void Escape(State state, Expression value, string action, Func<LocalVariable, string?> destination)
    {
        foreach(var leaf in OwnershipAnalyzer.Selected(value).Where(leaf => !refused.Contains(leaf)))
        {
            if(LentIn(state, leaf, destination) is var (lent, tier, reached))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.LentReferenceEscapes, leaf.Node, [leaf],
                    new EnumValue(action), new EnumValue(tier), new NameValue(lent.Name), new NameValue(reached));
            }
        }
    }

    private bool OwnedBinding(Expression target)
    {
        return OwnedTargets.Of(target, OwnsBinding, Aliased, OwnedSlots.Clones) is { Kind: OwnedTarget.Binding or OwnedTarget.Slot };
    }

    private bool OwnsBinding(LocalVariable local)
    {
        return local.Parameter is null && (Honoured(local) == OwnershipKind.Owned || (LocalOwnership.IsCandidate(local) && locals.Of(local) == ThisTier.Owned && !locals.Failed(local)));
    }

    private LocalVariable? Written(Expression target)
    {
        return OwnershipAnalyzer.Unwrapped(target) switch
        {
            LocalReferenceExpression { Local.IsRef: true, Local: var alias } => Aliased(alias) is LocalReferenceExpression { Local.IsRef: false } referent ? referent.Local : null,
            LocalReferenceExpression { Local: var written } => written,
            _ => null,
        };
    }

    private string? Outlives(LocalVariable written, LocalVariable lent)
    {
        if(own is not null && !own.Contains(written))
        {
            return $"in '{written.Name}', declared outside this closure";
        }

        if(locals.IsCaptured(written))
        {
            return $"in '{written.Name}', which a closure captures";
        }

        if(!declaringBlocks.TryGetValue(written, out var outer) || !declaringBlocks.TryGetValue(lent, out var inner) || ReferenceEquals(outer, inner))
        {
            return null;
        }

        for(var node = inner; parents.TryGetValue(node, out var parent); node = parent)
        {
            if(ReferenceEquals(parent, outer))
            {
                return $"in '{written.Name}', declared outside the block that holds '{lent.Name}'";
            }
        }

        return null;
    }

    private (LocalVariable Lent, string Tier, string Destination)? LentIn(State state, Expression leaf, Func<LocalVariable, string?> destination)
    {
        if((ThisTiers.IsValue(leaf.Type) || Origins.IsUnchangeable(leaf.Type)) && !OwnedSlots.IsOwnedValue(leaf.Type))
        {
            return null;
        }

        switch(OwnershipAnalyzer.Unwrapped(leaf))
        {
            case LocalReferenceExpression { Local: var local }:
                foreach(var held in ValuesOf(state.Values, Place.Of(local)).OfType<LocalVariable>().OrderBy(value => value.Name, StringComparer.Ordinal))
                {
                    if(LentKind(state, held, []) is { } tier && destination(held) is { } reached)
                    {
                        return (held, tier, reached);
                    }
                }

                return null;

            case MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } when Place.Holds(field, receiver.Type):
                return LentIn(state, receiver, destination);

            default:
                return null;
        }
    }

    private string? LentKind(State state, LocalVariable value, HashSet<LocalVariable> seen)
    {
        if(!seen.Add(value) || NonOwningKind(value) is not { } kind || kind == "ref")
        {
            return null;
        }

        return !locals.IsLoan(value) || !state.Leases.TryGetValue(value, out var loans) || loans.IsEmpty
            || loans.Any(loan => Tracked(loan.Lender) || LentKind(state, loan.Lender.Root, seen) is not null) ? kind : null;
    }

    internal static string? StoredIn(Expression target, Func<LocalVariable, Expression?> referent)
    {
        return target switch
        {
            LocalReferenceExpression { Local: { Parameter.Modifier: var modifier } parameter } when(modifier.IsRef && modifier.Ownership != OwnershipKind.Borrowed) || modifier.Direction == ByRefDirection.Out
                => $"in parameter '{parameter.Name}', which its caller holds",
            LocalReferenceExpression { Local: { IsRef: true } alias } when referent(alias) is { } slot && ThisTiers.OwnedSlot(slot) is not null => null,
            LocalReferenceExpression { Local: { IsRef: true } alias } when referent(alias) is { } storage and not LocalReferenceExpression
                => $"in '{alias.Name}', which refers to {(Spelled(storage) is { } path ? $"'{path}'" : "storage outside this scope")}",
            LocalReferenceExpression or TupleLiteralExpression => null,
            IndexExpression index => Spelled(index.Receiver) is { } holder ? $"in an element of '{holder}'" : "in an element",
            _ when ThisTiers.OwnedSlot(target) is not null => null,
            _ => Spelled(target) is { } written ? $"in '{written}'" : "in storage outside this scope",
        };
    }

    internal static string? Spelled(Expression expression)
    {
        return OwnershipAnalyzer.Unwrapped(expression) switch
        {
            MemberAccessExpression { Receiver: TypeReferenceExpression owner } access => $"{owner.ReferencedType.Name}.{access.MemberName}",
            MemberAccessExpression { Receiver: var receiver } access => Spelled(receiver) is { } holder ? $"{holder}.{access.MemberName}" : access.MemberName,
            IndexExpression index => Spelled(index.Receiver) is { } holder ? $"{holder}[]" : null,
            var other => Path(other),
        };
    }

    private string? Returning(ReturnStatement returned)
    {
        object node = returned;

        while(parents.TryGetValue(node, out var parent))
        {
            switch(parent)
            {
                case LocalFunctionStatement { Function: var function }:
                    return OwnershipAnalyzer.ReturnsOwned(function) ? null : $"from '{function.Name}'";
                case LambdaExpression or AsyncBlockExpression:
                    return "from a lambda";
            }

            node = parent;
        }

        return owning is not null || (context.MemberOf(returned) is Method refused && DeclarationTiers.GivesOwned(refused) && !OwnershipAnalyzer.ReturnsOwned(refused)) ? null
            : context.MemberOf(returned) is Method { Name: var name } ? $"from '{name}'" : "from this body";
    }

    // A ref local stands for the storage its declaration names, so a store through it or of it is judged
    // as a store to or of that storage. A ref parameter has no declaration here: what it stands for is
    // the caller's and stays unknown.
    private Expression? Aliased(LocalVariable alias)
    {
        return alias.IsRef && declaringBlocks.TryGetValue(alias, out var home) && home is Block block
            && block.Statements.OfType<LocalDeclarationStatement>().FirstOrDefault(candidate => ReferenceEquals(candidate.Local, alias)) is { Initializer: { } aliased }
            ? OwnershipAnalyzer.Unwrapped(aliased) : null;
    }
}