using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal readonly record struct EmptyElement(Place Array, object Index);

internal static partial class UsesTable
{
    private static readonly Call ForgetEmpty = new() { InvalidatesStorage = true };

    private static Call RetainedRefusal(object at, string reason)
    {
        return RefusedAt(RowReason.RetainedArrayLease, at, reason);
    }

    private static EmptyElement? ElementLocation(IndexExpression index, BodyView view)
    {
        if(index.FromEnd is not null || index.Slice is not null || Operand(index.Receiver, view).Places is not [var storage])
        {
            return null;
        }

        object? key = index.Index switch
        {
            LiteralExpression literal => IntegralConstant.Of(literal.Value),
            LocalReferenceExpression { Local.IsRef: false } variable => variable.Local,
            _ => null,
        };

        return key is null ? null : new EmptyElement(storage, key);
    }

    private static ImmutableArray<Call> EmptyOnBranch(FlowStep step, BodyView view)
    {
        return step is { Holds: true, Node: IsPatternExpression { Scrutinee: IndexExpression index, Pattern: TypeTestPattern { TestsAbsence: true, Binding: null } } }
            && ElementLocation(index, view) is { } empty
            ? [new Call { ProvenEmpty = empty }] : [];
    }

    private static bool InvalidatesEmpty(FlowStep step)
    {
        return step.Kind switch
        {
            FlowStepKind.Evaluate => step.Node is not (LocalReferenceExpression or LiteralExpression or VoidLiteralExpression
                or IndexExpression { Indexer: null, FromEnd: null, Slice: null } or IsPatternExpression or Block or IfStatement
                or ExpressionStatement or ThisExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
                or BinaryExpression { Operator: null, OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }),
            FlowStepKind.Run => step.Node is not (IsPatternExpression or TypeTestPattern { TestsAbsence: true }),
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

        if(RetainIn(slot.Array, source, view, out var refusal) is not { } borrow)
        {
            return [RetainedRefusal(source, refusal)];
        }

        return [new Call
        {
            Uses = [.. Takes.Location(Operand(index, view), UseAction.Write, index, view), borrow],
            RequiresEmpty = (slot, index),
        }];
    }

    private static ImmutableArray<Call> FillOwnedElement(IndexExpression index, Expression source, Stands value, BodyView view)
    {
        return ElementLocation(index, view) is { } slot
            ? Takes.After([value], new Call
            {
                Uses = [.. Takes.Location(Operand(index, view), UseAction.Write, index, view), .. MoveTo(value, source, view, "store", "in the array")],
                RequiresEmpty = (slot, index),
            })
            : [RetainedRefusal(index, "the destination must identify the same array and index as its guard")];
    }

    private static ImmutableArray<Call> ArrayEntries(ArrayLiteralExpression literal, BodyView view)
    {
        if(!BorrowedElements.In(literal.Type))
        {
            return Gathering(literal.Elements, _ => view.IsOwnedValue(literal.Type) ? null : (RowReason.Shared, literal.Type),
                UseAction.Move, YieldedBy(literal, view), view, "in an array");
        }

        if(view.Taker(literal) is not LocalDeclarationStatement holder || view.TierOf(holder.Local) != Holder.Owner)
        {
            return [RetainedRefusal(literal, "the literal must initialize a local owner with a known lifetime")];
        }

        var uses = ImmutableArray.CreateBuilder<Use>();
        foreach(var entry in literal.Elements)
        {
            if(entry is VoidLiteralExpression { Reading: VoidReading.Absence })
            {
                continue;
            }

            if(RetainIn(new Place(holder.Local), entry, view, out var refusal) is not { } borrow)
            {
                return [RetainedRefusal(entry, refusal)];
            }

            uses.Add(borrow);
        }

        return [new Call { Uses = uses.ToImmutable(), Starts = YieldedBy(literal, view) }];
    }

    private static (ImmutableArray<Use> Uses, RowRefusal? Refused) RetainedArgument(
        CallReceiver? receiver, CallArgument argument, ImmutableArray<Use> passed, ThisTier receiverTier, BodyView view)
    {
        if(receiver?.Stands.Places is not [{ IsField: false } destination]
            || passed is not [{ Action: UseAction.Borrow } borrow]
            || receiverTier == ThisTier.Owned)
        {
            return Refuse(RowReason.RetainedArrayLease, argument.Value, "the call needs a stable receiver with a known lifetime");
        }

        return RetainIn(destination, argument.Value, view, out var refusal) is { } retained
            ? ([borrow with { Until = retained.Until }], null)
            : Refuse(RowReason.RetainedArrayLease, argument.Value, refusal);
    }

    private static Use? RetainIn(Place destination, Expression source, BodyView view, out string refusal)
    {
        refusal = "the lender must be a named value that outlives the receiver";
        if(source is not LocalReferenceExpression { Local: var lender } || !view.IsOwnedValue(source.Type)
            || lender.IsRef || Operand(source, view).Places is not [var place])
        {
            return null;
        }

        if(destination.IsField && (!BodyView.IsReceiver(destination.Root)
            || destination.Path is not [Field { Modifiers: { IsStatic: false, IsReadonly: true } } field]
            || !OwnedSlots.IsOwned(field, field.DeclaringType, view.Clones) || !BorrowedElements.In(field.Type)))
        {
            refusal = "the backing storage must stay owned by the receiver for its lifetime";
            return null;
        }

        object holder;
        if(BodyView.IsReceiver(destination.Root))
        {
            if(lender.Parameter is not { IsRetainedByReceiver: true } || !view.Parameters.Contains(lender))
            {
                refusal = "retention in this receiver requires a declared capture of this parameter";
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

        return new Use(place, view.HolderOf(place), UseAction.Borrow, source, new RetainedBy(new Place(holder)));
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

    private static RetainedDestination? Destination(LocalDeclarationStatement declaration, BodyView view)
    {
        return declaration.Initializer is LocalReferenceExpression source && view.IsOwnedValue(source.Type)
            && view.TierOf(declaration.Local) == Holder.Owner
            ? new RetainedDestination(declaration.Local, lender => lender is LocalVariable local && Outlives(local, declaration, view))
            : null;
    }

    private static bool RetainedSlot(Expression side)
    {
        return side is IndexExpression index && BorrowedElements.In(index.Receiver.Type);
    }

    private static bool SameArray(Expression left, Expression right)
    {
        return left is IndexExpression { Receiver: LocalReferenceExpression first }
            && right is IndexExpression { Receiver: LocalReferenceExpression second }
            && ReferenceEquals(first.Local, second.Local);
    }
}