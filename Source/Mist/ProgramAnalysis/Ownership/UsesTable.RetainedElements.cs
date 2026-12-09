using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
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
        if(index.Receiver is not LocalReferenceExpression receiver || index.FromEnd is not null || index.Slice is not null)
        {
            return null;
        }

        object? key = index.Index switch
        {
            LiteralExpression literal => IntegralConstant.Of(literal.Value),
            LocalReferenceExpression { Local.IsRef: false } variable => variable.Local,
            _ => null,
        };

        return key is null ? null : new EmptyElement(Named(index, new Place(receiver.Local), view), key);
    }

    private static ImmutableArray<Call> EmptyOnBranch(FlowStep step, BodyView view)
    {
        return step is { Holds: true, Node: IsPatternExpression { Scrutinee: IndexExpression index, Pattern: TypeTestPattern { TestsAbsence: true, Binding: null } } }
            && BorrowedElements.In(index.Receiver.Type) && ElementLocation(index, view) is { } empty
            ? [new Call { ProvenEmpty = empty }] : [];
    }

    private static bool InvalidatesEmpty(FlowStep step)
    {
        return step.Kind switch
        {
            FlowStepKind.Evaluate => step.Node is not (LocalReferenceExpression or LiteralExpression or VoidLiteralExpression
                or IndexExpression { Indexer: null, FromEnd: null, Slice: null } or IsPatternExpression or Block or IfStatement
                or ExpressionStatement),
            FlowStepKind.Run => step.Node is not (IsPatternExpression or TypeTestPattern { TestsAbsence: true }),
            FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind or FlowStepKind.Leave => true,
            _ => false,
        };
    }

    private static ImmutableArray<Call> CaptureElement(IndexExpression index, Expression source, BodyView view)
    {
        if(ElementLocation(index, view) is not { Array.Root: LocalVariable holder } slot || view.TierOf(holder) != Holder.Owner
            || view.DeclarationOf(holder) is not LocalDeclarationStatement declaration)
        {
            return [RetainedRefusal(index, "the lifetime of the array owning this slot must be known here")];
        }

        if(Capture(source, declaration, view) is not { } borrow)
        {
            return [RetainedRefusal(source, "the lender must be a named value that outlives the array")];
        }

        return [new Call
        {
            Uses = [.. Takes.Location(Operand(index, view), UseAction.Write, index, view), borrow],
            RequiresEmpty = (slot, index),
        }];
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

            if(Capture(entry, holder, view) is not { } borrow)
            {
                return [RetainedRefusal(entry, "the lender must be a named value that outlives the array")];
            }

            uses.Add(borrow);
        }

        return [new Call { Uses = uses.ToImmutable(), Starts = YieldedBy(literal, view) }];
    }

    private static Use? Capture(Expression source, LocalDeclarationStatement holder, BodyView view)
    {
        if(source is not LocalReferenceExpression { Local: var lender } || !view.IsOwnedValue(source.Type)
            || lender.IsRef || !Outlives(lender, holder, view) || Operand(source, view).Places is not [var place])
        {
            return null;
        }

        return new Use(place, view.HolderOf(place), UseAction.Borrow, source, new RetainedBy(holder.Local));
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
        return declaration.Initializer is LocalReferenceExpression source && BorrowedElements.In(source.Type)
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