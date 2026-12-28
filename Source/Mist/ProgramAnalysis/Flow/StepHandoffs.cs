using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct StepHandoffs(FlowGraphs Graphs, object Site, Signatures? Signatures)
{
    public IEnumerable<ValueHandoff> Transfers(ProvenOffsets? offsets = null)
    {
        return Ordered(offsets).Where(item => !item.IsLoan);
    }

    public IEnumerable<ValueHandoff> Ordered(ProvenOffsets? offsets = null)
    {
        switch(Site)
        {
            case InvocationExpression or NewExpression:
                if(Site is InvocationExpression && Receiver(offsets) is { IsLoan: false } receiver)
                {
                    yield return receiver;
                }

                var last = HandoffTime.LastPropagation(Site);
                foreach(var argument in Arguments(last, offsets))
                {
                    yield return argument;
                }

                if(Site is not NewExpression creation)
                {
                    break;
                }

                foreach(var entry in creation.Initializer)
                {
                    if(ReferenceEquals(entry, last))
                    {
                        last = null;
                    }

                    if(Stores(Graphs, entry) || (offsets is not null && last is not null))
                    {
                        yield return new(Site, entry.Value, entry, HandoffRole.Entry, new(null, last));
                    }
                }

                break;

            case ArrayLiteralExpression literal:
                foreach(var (index, element) in literal.Elements.Index())
                {
                    if(BorrowedElements.SelectLease(literal.ElementType, element) is null)
                    {
                        yield return new(Site, element, literal, HandoffRole.ArrayElement, HandoffTime.In(Graphs, literal.Elements, index, offsets: offsets));
                    }
                }

                break;

            case TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } unpack when tuple.Elements.Count == unpack.Targets.Count:
                foreach(var (index, element) in tuple.Elements.Index())
                {
                    var target = unpack.Targets[index];
                    if(TakesElement(target, element))
                    {
                        yield return new(Site, element, target, HandoffRole.TupleElement, HandoffTime.In(Graphs, tuple.Elements, index, offsets: offsets));
                    }
                }

                break;

            case LocalDeclarationStatement { Initializer: { } value } declaration:
                yield return new(Site, value, declaration.Local, HandoffRole.Declaration);
                break;

            case ReturnStatement { Value: { } returned }:
                yield return new(Site, returned, Site, HandoffRole.Return);
                break;

            case ReplaceExpression replacement:
                var replace = SourceWrite.Of(replacement);
                if(BorrowedElements.SelectLease(replace.Target.Type, replace.Value) is null)
                {
                    yield return new(Site, replace.Value, replace.Target, replace.Kind == WriteKind.Replace ? HandoffRole.Replacement : HandoffRole.TakeSource);
                }

                break;

            default:
                foreach(var loan in OperatorLoans())
                {
                    yield return loan;
                }

                if(SourceWrite.Assignment(Site) is { } write)
                {
                    yield return new(Site, write.Value, write.Target, HandoffRole.Assignment);
                }

                if(IndexHandoffs.Repeated(Graphs, Site) is { } repeated)
                {
                    if(!IndexHandoffs.IsCopied(repeated.Index.Type))
                    {
                        yield return new(Site, repeated.Index, repeated, HandoffRole.RepeatedIndex);
                    }
                }
                else if(IndexHandoffs.OperandsOf(Site) is [var operand, ..] indexed)
                {
                    yield return new(Site, operand, Site, HandoffRole.Index, HandoffTime.In(Graphs, indexed, 0, offsets: offsets));
                }

                break;
        }
    }

    public IEnumerable<ValueHandoff> ArgumentLoans()
    {
        return Site is InvocationExpression or NewExpression
            ? Arguments(HandoffTime.LastPropagation(Site), null).Where(item => item.IsLoan) : OperatorLoans();
    }

    private IEnumerable<ValueHandoff> Arguments(ObjectInitializerAssignment? propagation, ProvenOffsets? offsets)
    {
        var arguments = Site is InvocationExpression call ? call.Arguments : ((NewExpression)Site).Arguments;
        foreach(var input in ArgumentInput.Of(Site))
        {
            if(Passing(input, ordinary: true) is { } role)
            {
                yield return new(Site, input.Source, input.Formal ?? Site, role, HandoffTime.In(Graphs, arguments, input.Index, propagation, offsets));
            }
        }
    }

    private IEnumerable<ValueHandoff> OperatorLoans()
    {
        if(AppliedOperator.Dispatch(Site) is not { } applied || Site is CastExpression { IsConditional: true }
            || applied.Method is CastOperator { CopiesClone: true } or CastOperator { ClonesThrough: not null })
        {
            yield break;
        }

        var operands = applied.Operands;
        var parameters = applied.Method.ParametersList;
        foreach(var input in ArgumentInput.Bind(operands, parameters))
        {
            if(Site is CompoundAssignmentExpression && (parameters.Count != 2 || input.Index == 0))
            {
                continue;
            }

            if(Passing(input, ordinary: false) is { } role)
            {
                yield return new(Site, input.Source, input.Formal!, role, HandoffTime.In(Graphs, operands, input.Index));
            }
        }
    }

    private HandoffRole? Passing(ArgumentInput input, bool ordinary)
    {
        if(input.Formal is { } parameter && (input.LendsStorage || LentValues.ReadonlyTemporary(input.Source, parameter, CallArguments.Callee(Site), Graphs.Clones)))
        {
            return HandoffRole.LocationLoan;
        }

        if(!ordinary)
        {
            return null;
        }

        if(input.Modifier is { IsRef: false, Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed })
        {
            return HandoffRole.ArgumentLoan;
        }

        return Takes(Graphs, input) ? HandoffRole.Argument : null;
    }

    public static bool Takes(FlowGraphs graphs, ArgumentInput input)
    {
        return !input.Lends && (!LocalLifetimes.IsScoped(graphs, input.Source.Type) || input.Modifier.Ownership == OwnershipKind.Owned);
    }

    public ValueHandoff? Receiver(ProvenOffsets? offsets = null)
    {
        switch(Site)
        {
            case InvocationExpression call:
                var explicitReceiver = (call.Receiver as MemberAccessExpression)?.Receiver;
                if(call.Method is { } method && OwnedReceivers.TakesThis(method, Signatures))
                {
                    if(method.Name == "Drop" && explicitReceiver is not null)
                    {
                        return new(Site, explicitReceiver, method, HandoffRole.Drop);
                    }

                    if(OwnedReceivers.Declared(Graphs, method) is null)
                    {
                        return null;
                    }

                    var receiver = Operands.ReceiverOf(call);
                    return new(Site, receiver ?? call.Receiver, method, receiver is null ? HandoffRole.ImplicitReceiver : HandoffRole.Receiver,
                        HandoffTime.In(Graphs, call.Arguments, -1, offsets: offsets));
                }

                return explicitReceiver is null ? null : Borrow(explicitReceiver, call.Method?.Modifiers.IsRef != false, HandoffTime.In(Graphs, call.Arguments, -1, offsets: offsets));
            case MemberAccessExpression { MovesReceiver: false, Member: not (null or MethodGroupResult) } read:
                return Borrow(read.Receiver, SourcePlace.Of(read).ReturnsRef);
            case IndexExpression index:
                return Borrow(index.Receiver, index.Indexer?.Modifiers.IsRef == true);
            case CloneExpression clone when Graphs.Check()?.RunsClone(clone) == true:
                return Borrow(clone.Source, false);
            default:
                return null;
        }
    }

    private ValueHandoff Borrow(Expression receiver, bool retained, HandoffTime time = default)
    {
        return new(Site, receiver, Site, retained ? HandoffRole.RetainedReceiver : HandoffRole.ReceiverLoan, time);
    }

    public ValueHandoff? DeclarationLoan(LocalTiers tiers)
    {
        return Site is LocalDeclarationStatement { Initializer: { } value } declaration
            && (tiers.IsLoan(declaration.Local) || declaration.Local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen)
            ? new(Site, value, declaration.Local, HandoffRole.DeclarationLoan) : null;
    }

    private bool TakesElement(LocalVariable target, Expression element)
    {
        var graphs = Graphs;
        return LifetimeOwners.Owns(graphs, target.Type, target.IsRef, target.Ownership)
            || (!target.IsRef && target.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                && LocalLifetimes.IsRelevant(graphs, target.Type) && HandoffValues.Elements(graphs, element).Any(leaf => HeldOperands.IsFreshElement(graphs, leaf)));
    }

    internal static bool Keeps(FlowGraphs flowGraphs, Expression target, Expression value)
    {
        if(target is IndexExpression retained && BorrowedElements.In(retained.Receiver.Type))
        {
            return BorrowedElements.OtherAlternative(retained.Type, value) is { } stored && OwnedTypes.IsOwnedValue(stored, flowGraphs.Clones);
        }

        return OwnedSlots.OwnedSlot(target) is not null || SourcePlace.Of(target) switch
        {
            { Index: { Indexer: null } index } => OwnedTypes.OwnedArrayElement(index.Receiver.Type, flowGraphs.Clones) is not null,
            { Property.IsProjectedStorage: true } => LocalLifetimes.IsTracked(flowGraphs, target.Type),
            { Field: { } field } => Keeps(flowGraphs, field),
            _ => false,
        };
    }

    private static bool Stores(FlowGraphs flowGraphs, ObjectInitializerAssignment entry)
    {
        return new SourceInitializer(entry).Member switch
        {
            Field field => Keeps(flowGraphs, field) || (!field.Modifiers.IsStatic && LocalLifetimes.IsRelevant(flowGraphs, field.Type)),
            Property { Modifiers.IsStatic: false } => entry.TargetType is { } target && LocalLifetimes.IsRelevant(flowGraphs, target),
            _ => false,
        };
    }

    private static bool Keeps(FlowGraphs flowGraphs, Field field)
    {
        return !field.Modifiers.IsStatic && (OwnedProvenance.IsOwned(field) || LocalLifetimes.IsTracked(flowGraphs, field.Type));
    }
}