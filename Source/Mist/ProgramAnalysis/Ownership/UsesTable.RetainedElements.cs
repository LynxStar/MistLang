using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

internal readonly record struct SlotFact(Place Array, object Index, bool RequiresVoid = true);

internal static partial class UsesTable
{
    private static readonly Call ForgetSlotFacts = new() { InvalidatesStorage = true };

    private static Call RetainedRefusal(object at, string reason)
    {
        return RefusedAt(RowReason.RetainedArrayLease, at, reason);
    }

    private static SlotFact? ElementLocation(IndexExpression index, BodyView view)
    {
        if(index.FromEnd is not null || index.Slice is not null)
        {
            return null;
        }

        var storage = StoragePlace(index.Receiver, view);
        var key = IndexKey(index.Index);
        return storage is { } array && key is not null ? new SlotFact(array, key) : null;
    }

    private static Int128? SlotNumber(IndexExpression index, BodyView view)
    {
        if(index.FromEnd is not null || index.Slice is not null)
        {
            return null;
        }

        var operand = IndexOperand(index.Index);
        return operand is LocalReferenceExpression { Local.IsRef: false } local ? view.SlotIndex(local) : Requirement.Constant(operand);
    }

    private static object? IndexKey(Expression expression)
    {
        return IndexOperand(expression) switch
        {
            LiteralExpression literal => IntegralConstant.Of(literal.Value),
            LocalReferenceExpression { Local.IsRef: false } variable => variable.Local,
            _ => null,
        };
    }

    internal static Expression IndexOperand(Expression expression)
    {
        while(expression is ImplicitConversionExpression { Operator: null } conversion
            && ReferenceEquals(Requirement.Unrefined(conversion.Operand.Type), Requirement.Unrefined(conversion.Type)))
        {
            expression = conversion.Operand;
        }

        return expression;
    }

    private static Place? StoragePlace(Expression expression, BodyView view)
    {
        return Operand(expression, view).Places is [var place] ? place : expression switch
        {
            ThisExpression => BodyView.ThisPlace,
            LocalReferenceExpression { Local.IsRef: false } local => new Place(local.Local),
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } field => BodyView.ThisPlace.Field(field.Field),
            MemberAccessExpression { Member: FieldResult field, IsConditional: false } access => StoragePlace(access.Receiver, view)?.Field(field.Field.StorageSource ?? field.Field),
            _ => null,
        };
    }

    private static IEnumerable<Call> RequireStorage(InvocationExpression invocation, BodyView view)
    {
        var declaration = invocation.Method?.SourceDeclaration ?? invocation.Method;
        if(declaration is not { EmptyStorageConditions.Count: > 0 })
        {
            yield break;
        }

        var receiver = Operands.ReceiverOf(invocation) is { } written ? StoragePlace(written, view) : BodyView.ThisPlace;
        foreach(var condition in declaration.EmptyStorageConditions)
        {
            yield return receiver is { } holder && ArgumentInput.For(invocation, condition.IndexParameter) is { } argument && IndexKey(argument) is { } key
                ? new Call { RequiredSlot = (new SlotFact(holder.Field(condition.Field), key), invocation) }
                : RetainedRefusal(invocation, "the call must identify the storage and index in its precondition");
        }
    }

    private static ImmutableArray<Call> SlotFactsOnBranch(FlowStep step, BodyView view)
    {
        return step is { Holds: true, Node: IsPatternExpression { Scrutinee: IndexExpression index, Pattern: TypeTestPattern pattern } }
            && PermitsOverwrite(pattern, view)
            && ElementLocation(index, view) is { } empty
            ? [new Call { ProvenSlot = empty with { RequiresVoid = pattern.TestsAbsence } }] : [];
    }

    private static bool PermitsOverwrite(TypeTestPattern pattern, BodyView view)
    {
        return pattern is { Binding: null, Refinement: null } && (pattern.TestsAbsence
            || (pattern.Constituent is { } active && UntrackedConstituent(active, view)));
    }

    private static bool UntrackedConstituent(IMistType active, BodyView view)
    {
        return (OwnedTypes.IsCopyable(active, view.Clones) || OwnedTypes.Unwrapped(active) is ConcreteType)
            && BorrowedElements.Lease(active) is null && !view.IsOwnedValue(active) && !TaskResult.Awaits(active) && !LocalLifetimes.IsTracked(view.Graphs, active)
            && !LocalLifetimes.RunsKnownRelevantDrop(view.Graphs, active) && !LocalLifetimes.IsScoped(view.Graphs, active) && !ReleaseCalls.Drops(view.Graphs.Clones, active, awaitable: false).Any();
    }

    private static bool InvalidatesSlotFacts(FlowStep step, BodyView view)
    {
        if((step.Node is MemberAccessExpression length && SlotReads.IsLength(length))
            || step.Node is BinaryExpression
            {
                Operator: null or { Modifiers.IsIntrinsic: true },
                OperatorKind: BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual,
            })
        {
            return false;
        }

        if(step.Node is MemberAccessExpression access && view.Taker(access) is InvocationExpression { Method: not null } invocation
            && ReferenceEquals(invocation.Receiver, access))
        {
            return false;
        }

        return step.Kind switch
        {
            FlowStepKind.Evaluate => step.Node is not (LocalReferenceExpression or LiteralExpression or VoidLiteralExpression
                or IndexExpression { Indexer: null, FromEnd: null, Slice: null } or IsPatternExpression or Block or IfStatement
                or ImplicitConversionExpression { Operator: null } or ExpressionStatement or ThisExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
                or FunctionReferenceExpression or MethodGroupExpression or MemberAccessExpression { Member: MethodGroupResult }
                or BinaryExpression { Operator: null, OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }),
            FlowStepKind.Run => step.Node is not (IsPatternExpression or TypeTestPattern { Binding: null, Refinement: null }),
            FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind or FlowStepKind.Leave => true,
            _ => false,
        };
    }

    private static ImmutableArray<Call> CaptureElement(IndexExpression index, Expression source, BodyView view)
    {
        if(ElementLocation(index, view) is not { } slot)
        {
            return [RetainedRefusal(index, "the destination must identify the same array and index as its guard")];
        }

        if(BorrowedElements.IsOtherAlternative(index.Type, source) || UntrackedEntry(index.Type, source, view))
        {
            return FillTrackedElement(index, source, Operand(source, view), view);
        }

        if(BorrowedElements.SelectLease(index.Type, source) is not { } lease)
        {
            return [RetainedRefusal(source, "the input must identify one qualified alternative")];
        }

        if(RetainIn(slot.Array, source, lease.Ownership, view, out var refusal) is not { } borrow)
        {
            return [RetainedRefusal(source, refusal)];
        }

        return [new Call
        {
            Uses = [.. Takes.Location(Operand(index, view), UseAction.Write, index, view), borrow],
            RequiredSlot = (slot with { RequiresVoid = false }, index),
        }];
    }

    private static bool UntrackedEntry(IMistType element, Expression source, BodyView view)
    {
        while(source is ImplicitConversionExpression { Operator: null } conversion && TypeIdentity.Same(element, conversion.Type))
        {
            source = conversion.Operand;
        }

        return source is VoidLiteralExpression { Reading: VoidReading.Absence } || (BorrowedElements.IsOtherAlternative(element, source) && OwnedTypes.IsCopyable(source.Type, view.Clones));
    }

    private static ImmutableArray<Call> FillTrackedElement(IndexExpression index, Expression source, Stands value, BodyView view)
    {
        return ElementLocation(index, view) is { } slot
            ? Takes.After([value], new Call
            {
                Uses = [.. Takes.Location(Operand(index, view), UseAction.Write, index, view), .. MoveTo(value, source, view, "store", "in the array")],
                RequiredSlot = (slot with { RequiresVoid = false }, index),
                Destination = Destination(slot.Array, view),
            })
            : [RetainedRefusal(index, "the destination must identify the same array and index as its guard")];
    }

    private static ImmutableArray<Call> ArrayEntries(ArrayLiteralExpression literal, BodyView view)
    {
        if(!BorrowedElements.In(literal.Type))
        {
            return Gathering(literal.Elements, _ => view.IsOwnedValue(literal.Type) ? null : (RowReason.Shared, literal.Type),
                UseAction.Move, YieldedBy(literal, view), view, "in an array", new RetainedDestination(literal, _ => true));
        }

        if(literal.Elements.All(entry => entry is VoidLiteralExpression { Reading: VoidReading.Absence }))
        {
            return [new Call { Starts = YieldedBy(literal, view) }];
        }

        if(view.Taker(literal) is not LocalDeclarationStatement holder || view.TierOf(holder.Local) != Holder.Owner)
        {
            return [RetainedRefusal(literal, "the literal must initialize a local owner with a known lifetime")];
        }

        var uses = ImmutableArray.CreateBuilder<Use>();
        for(var i = 0; i < literal.Elements.Count; i++)
        {
            var entry = literal.Elements[i];
            if(entry is VoidLiteralExpression { Reading: VoidReading.Absence })
            {
                continue;
            }

            if(BorrowedElements.IsOtherAlternative(literal.ElementType, entry))
            {
                uses.AddRange(MoveTo(Operand(entry, view), entry, view, "store", "in the array"));
                continue;
            }

            if(BorrowedElements.SelectLease(literal.ElementType, entry) is not { } lease)
            {
                return [RetainedRefusal(entry, "the input must identify one qualified alternative")];
            }

            Int128? slot = literal.ElementType is IQualifiedType { Ownership: OwnershipKind.Borrowed } ? i : null;
            if(RetainIn(new Place(holder.Local), entry, lease.Ownership, view, out var refusal, slot) is not { } borrow)
            {
                return [RetainedRefusal(entry, refusal)];
            }

            uses.Add(borrow);
        }

        return [new Call { Uses = uses.ToImmutable(), Starts = YieldedBy(literal, view), Destination = Destination(holder, view) }];
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) RetainedArgument(
        CallReceiver? receiver, CallArgument argument, ImmutableArray<Use> passed, ThisTier receiverTier, BodyView view)
    {
        if(receiver?.Stands.Places is not [{ IsField: false } destination]
            || passed is not [{ Action: UseAction.Borrow or UseAction.Freeze or UseAction.LiveView } input]
            || receiverTier == ThisTier.Owned)
        {
            return Refuse(RowReason.RetainedArrayLease, argument.Value, "the call needs a stable receiver with a known lifetime");
        }

        return RetainIn(destination, argument.Value, argument.Parameter.RetainedOwnership, view, out var refusal) is { } retained
            ? ([input with { Until = retained.Until }], null)
            : Refuse(RowReason.RetainedArrayLease, argument.Value, refusal);
    }

    private static Use? RetainIn(Place destination, Expression source, OwnershipKind mode, BodyView view, out string refusal, Int128? slot = null)
    {
        refusal = "the lender must be a named value that outlives the receiver";
        if(source is not LocalReferenceExpression { Local: var lender } || !view.IsOwnedValue(source.Type)
            || (lender.IsRef && view.TierOf(lender) != Holder.ReadonlyRef) || Operand(source, view).Places is not [var place])
        {
            return null;
        }

        if(mode == OwnershipKind.ReadonlyRef && !OwnedTypes.IsReferenceStorage(source.Type))
        {
            refusal = "retaining a live view requires a reference-type referent";
            return null;
        }

        if(destination.IsField && !IsRetainedBacking(destination, view))
        {
            refusal = "the backing storage must stay owned by the receiver for its lifetime";
            return null;
        }

        object holder;
        if(BodyView.IsReceiver(destination.Root))
        {
            if(lender.Parameter?.RetainedOwnership != mode || !view.Parameters.Contains(lender))
            {
                refusal = "the parameter must declare a capture with the lease mode stored in this receiver";
                return null;
            }

            holder = BodyView.ThisRoot;
        }
        else if(destination.Root is LocalVariable local && view.TierOf(local) == Holder.Owner
            && view.DeclarationOf(local) is LocalDeclarationStatement declaration && Outlives(lender, declaration, view))
        {
            holder = local;
        }
        else
        {
            return null;
        }

        var grant = Levels.OfArgument(ParameterModifier.ForQualification(mode))!.Value;
        var storage = new Place(holder);
        if(slot is { } number && holder is LocalVariable)
        {
            storage = storage.Field(new ArraySlot(number));
        }

        return new Use(place, view.HolderOf(place), grant, source, new RetainedBy(storage, OwnershipTable.Granted(grant)!.Value));
    }

    private static bool Outlives(LocalVariable lender, LocalDeclarationStatement holder, BodyView view)
    {
        if(lender.Parameter is not null && view.Parameters.Contains(lender))
        {
            return true;
        }

        if(view.DeclarationOf(lender) is not LocalDeclarationStatement declaration || view.Taker(declaration) is not Block scope)
        {
            return false;
        }

        for(object child = holder; view.Taker(child) is { } parent; child = parent)
        {
            if(ReferenceEquals(parent, scope))
            {
                return child is Statement statement && scope.Statements.TakeWhile(item => !ReferenceEquals(item, statement)).Contains(declaration);
            }
        }

        return false;
    }

    private static RetainedDestination? Destination(Place place, BodyView view)
    {
        return place is { IsField: false, Root: LocalVariable local } && view.TierOf(local) == Holder.Owner
            && view.DeclarationOf(local) is LocalDeclarationStatement declaration
            ? new RetainedDestination(local, lender => lender.Root is LocalVariable variable && Outlives(variable, declaration, view))
            : null;
    }

    private static RetainedDestination? Destination(LocalDeclarationStatement declaration, BodyView view)
    {
        return declaration.Initializer is { } source && view.IsOwnedValue(source.Type)
            && view.TierOf(declaration.Local) == Holder.Owner
            ? new RetainedDestination(declaration.Local, lender => lender.Root is LocalVariable local && Outlives(local, declaration, view))
            : null;
    }

    private static bool RetainedSlot(Expression side)
    {
        return side is IndexExpression { Indexer: null } index && OwnedTypes.MayRetain(index.Type);
    }

    private static bool IsRetainedBacking(Place storage, BodyView view)
    {
        return IsOwnedBacking(storage, view) && storage.Path is [Field field] && BorrowedElements.In(field.Type);
    }

    private static bool IsOwnedBacking(Place place, BodyView view)
    {
        return BodyView.IsReceiver(place.Root) && place.Path is [Field field]
            && OwnedSlots.IsOwned(field, field.DeclaringType, view.Clones)
            && (field.Modifiers.IsReadonly || field.Modifiers.Accessibility == Accessibility.Private);
    }

    private static bool SameStorageHolder(Expression left, Expression right, BodyView view)
    {
        return ArrayPlace(left, view) is { } first && ArrayPlace(right, view) is { } second
            && (first == second || (IsOwnedBacking(first, view) && IsOwnedBacking(second, view)));
    }

    private static Place? ArrayPlace(Expression side, BodyView view)
    {
        if(side is not IndexExpression { Indexer: null, Slice: null } index)
        {
            return null;
        }

        return index.Receiver switch
        {
            LocalReferenceExpression local => new Place(local.Local),
            FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult, IsConditional: false }
                when Operand(index.Receiver, view).Places is [var storage] && IsOwnedBacking(storage, view) => storage,
            _ => null,
        };
    }
}