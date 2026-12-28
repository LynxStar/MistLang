using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class LocalLifetimes
{
    private readonly record struct Change(object Owner, bool Owned, Expression At, bool AtArgument = false, ArgumentSelection? Deferred = null);

    private IEnumerable<Change> Changes(Holdings state, FlowStep step)
    {
        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && owners.Owns(expression)
            && ResultTransfers.Source(expression) is { } input && Source(input, state) is { } previous)
        {
            yield return new(previous, false, expression);
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression leaf } && selected.TryGetValue(leaf, out var selection)
            && selection.Deferred is null && Chosen(leaf, state) is { } chosen)
        {
            yield return new(chosen, false, leaf);
        }

        foreach(var change in step.Kind == FlowStepKind.Evaluate ? AliasableChanges(step.Node, state) : [])
        {
            yield return change;
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression installed }
            && owners.InstalledFrom(installed) is { } holder && state.ContainsKey(holder))
        {
            yield return new(holder, false, installed);
            yield break;
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
            && owners.TargetOf(SourceWrite.Of(compound).Target) is { } updated && state.ContainsKey(updated))
        {
            yield return new(updated, true, compound);
        }

        foreach(var handoff in step.Transfers(owners.Handoffs))
        {
            foreach(var change in HandedOn(handoff, state))
            {
                yield return change;
            }
        }
    }

    private IEnumerable<Change> HandedOn(ValueHandoff handoff, Holdings state)
    {
        if(pending.TryGetValue(handoff, out var leaves))
        {
            foreach(var leaf in leaves)
            {
                if(Chosen(leaf, state) is { } chosen)
                {
                    yield return new(chosen, false, leaf, Deferred: selected[leaf].Deferred);
                }
            }
        }

        var value = handoff.Value;
        var held = handoff.Held(flowGraphs).Where(state.ContainsKey);
        switch(handoff.Role)
        {
            case HandoffRole.Assignment:
                var destination = (Expression)handoff.Recipient;
                var target = owners.TargetOf(destination);
                var owner = target is not null && state.ContainsKey(target) ? target : null;
                if(owner is not null || StepHandoffs.Keeps(flowGraphs, destination, value))
                {
                    var store = new StoreTransfer((AssignmentExpression)handoff.Site, owner, Source(value, state));
                    if(store.Handoff is { } moved)
                    {
                        yield return moved;
                    }

                    if(store.Acquisition is { } acquired)
                    {
                        yield return acquired;
                    }
                }

                yield break;

            case HandoffRole.Index:
                if(handoff.Site is AssignmentExpression assignment)
                {
                    foreach(var index in held)
                    {
                        yield return new(index, false, SourceWrite.Of(assignment).Value);
                    }
                }

                yield break;

            case HandoffRole.ImplicitReceiver:
                if(owners.Receiver is { } own && state.ContainsKey(own))
                {
                    yield return new(own, false, handoff.Mark, handoff.Time.Pending);
                }

                yield break;

            case HandoffRole.RepeatedIndex:
            case HandoffRole.Declaration when !owners.Owns(handoff.Recipient):
            case HandoffRole.TupleElement when owners.ElementOf((LocalVariable)handoff.Recipient) is null:
                yield break;
        }

        var sources = Source(value, state) is { } source ? held.Append(source) : held;
        foreach(var owner in sources.Distinct(ReferenceEqualityComparer.Instance))
        {
            yield return new(owner!, false, handoff.Mark, handoff.Time.Pending);
        }
    }

    private bool TakesSelection(ValueHandoff handoff)
    {
        return handoff.Role switch
        {
            HandoffRole.Declaration => owners.Owns(handoff.Recipient),
            HandoffRole.Assignment => owners.TargetOf((Expression)handoff.Recipient) is not null
                || StepHandoffs.Keeps(flowGraphs, (Expression)handoff.Recipient, handoff.Value),
            HandoffRole.TupleElement => handoff.Recipient is LocalVariable target && owners.ElementOf(target) is not null && !IsRelevant(flowGraphs, target.Type),
            HandoffRole.Argument => OwnedReceivers.Dropped(handoff.Site) is null,
            HandoffRole.TakeSource or HandoffRole.ImplicitReceiver or HandoffRole.Index or HandoffRole.RepeatedIndex => false,
            _ => true,
        };
    }

    private IEnumerable<Change> AliasableChanges(object node, Holdings state)
    {
        foreach(var handoff in node is IndexExpression access && plan.IsRepeated(access) ? [] : RelevantHandoffs.Of(flowGraphs, node))
        {
            if((owners.AliasableAt(handoff.Value) ?? owners.LambdaParameterAt(handoff.Value)) is { } handed && state.ContainsKey(handed)
                && !(handed is Field or Property && handoff.PassesArgument))
            {
                var time = HandoffTime.In(flowGraphs, handoff.Operands, handoff.Index, HandoffTime.LastPropagation(node));
                yield return new(handed, false, time.After ?? handoff.Value, AtArgument: time.Pending && node is not AssignmentExpression);
            }
        }

        var written = SourceWrite.Direct(node) switch
        {
            [{ Kind: WriteKind.Assign or WriteKind.Compound or WriteKind.TakeDestination } write] => write.Target,
            [{ Kind: WriteKind.Replace or WriteKind.TakeSource, Target: var target }] when owners.AliasableAt(target) is LocalVariable => target,
            [{ Kind: WriteKind.Replace, Target: var target }] when owners.AliasableAt(target) is Field or Property => target,
            _ => null,
        };
        if(written is not null && owners.AliasableAt(written) is { } renewed && state.TryGetValue(renewed, out var before)
            && !(before is Holding.Owned && owners.Tasks.ContainsKey(renewed)))
        {
            yield return new(renewed, true, (Expression)node);
        }
    }

    private bool NamesOneOwner(HandoffSource selection)
    {
        return owners.OwnerOf(selection.Value) is { } owner && !selection.Leaves.Any(owners.HeldOperands.Contains)
            && !owners.HasHomeIn(owner, BodyWalker.DescendantsAndSelf(selection.Value).ToHashSet(ReferenceEqualityComparer.Instance));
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

    private object? Source(Expression expression, Holdings state)
    {
        return owners.OwnerOf(expression) is { } owner && state.ContainsKey(owner) && !LifetimeOwners.RelevantOwner(flowGraphs, owner) ? owner : null;
    }

    private bool MayThrow(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate && !callees.Contains(step.Node) && step.Node switch
        {
            _ when SourceWrite.Assignment(step.Node)?.Target is LocalReferenceExpression => false,
            Expression expression when owners.AliasableAt(expression) is Property => false,
            Expression expression => MayThrow(flowGraphs, expression),
            ReturnStatement or BreakStatement or LocalFunctionStatement or ObjectInitializerAssignment => false,
            _ => true,
        };
    }

    internal static bool MayThrow(FlowGraphs flowGraphs, Expression expression)
    {
        return expression switch
        {
            CloneExpression copy when CloneCalls.Taken(flowGraphs, copy) is var moved && !ReferenceEquals(moved, copy) => MayThrow(flowGraphs, moved),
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