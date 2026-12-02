using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The rows that name a place. A field or tuple element reached through an Owned_Value always stands with its
/// place, because an assignment, a <c>ref</c> argument and a call made on it in place all need to find it; when
/// what it holds is copyable it stands as <see cref="StandsAs.Copy"/> with that place, so a taker of the value
/// sees a copy and a taker of the location sees where it is (ownership-v3 Requirement 21.10).
/// </summary>
internal static partial class UsesTable
{
    private static Stands Yielded(Expression node, BodyView view)
    {
        return view.IsOwnedValue(node.Type) ? Stands.Temporary(node) : Stands.Copy;
    }

    private static Stands Local(LocalReferenceExpression node, BodyView view)
    {
        var type = node.Local.Type;

        return view.IsOwnedValue(type) || TaskResult.Awaits(type) ? Stands.Of(new Place(node.Local)) : Stands.Copy;
    }

    private static Stands OfThis(Expression node, object slot, bool isStatic, IMistType? holder, BodyView view)
    {
        return isStatic || holder is null || !view.IsOwnedValue(holder) ? Stands.Copy : Field(Stands.Of(BodyView.ThisPlace), slot, node.Type, view);
    }

    private static Stands Field(Stands holder, object slot, IMistType type, BodyView view)
    {
        return holder.Places.IsEmpty
            ? Stands.Copy
            : new Stands(view.IsOwnedValue(type) ? StandsAs.Places : StandsAs.Copy, [.. holder.Places.Select(place => place.Field(slot))], holder.First);
    }

    private static Stands Accessed(MemberAccessExpression node, BodyView view)
    {
        return node.Member switch
        {
            FieldResult { Field.Modifiers.IsStatic: true } => Stands.Copy,
            FieldResult { Field: var field } => Field(Operand(node.Receiver, view), Slot(field, node.Receiver.Type), node.Type, view),
            PropertyResult => Yielded(node, view),
            _ => Stands.Nothing,
        };
    }

    private static ImmutableArray<Call> Accessing(MemberAccessExpression node, BodyView view)
    {
        return node.Member switch
        {
            FieldResult => Reading(node, view),
            PropertyResult { Property: var property } => CallOf(property, view.Signatures.OfGetter(property), ReceiverOf(node.Receiver, view), [], node, view, node),
            _ => [],
        };
    }

    private static ImmutableArray<Call> Reading(Expression node, BodyView view)
    {
        var stands = Operand(node, view);

        return stands.As != StandsAs.Copy || stands.Places.IsEmpty || IsNamed(node, view) ? [] : [new Call { Uses = Takes.By(stands, UseAction.Read, node, view) }];
    }

    private static bool IsNamed(Expression node, BodyView view)
    {
        return view.Taker(node) switch
        {
            MemberAccessExpression or ExtensionPropertyAccessExpression => true,
            IndexExpression index => ReferenceEquals(index.Receiver, node),
            _ => SlotOf(node, view) is { Parameter.Modifier.IsRef: true },
        };
    }

    private static object Slot(Field field, IMistType holder)
    {
        var type = OwnedTypes.Unwrapped(OptionalUnion.InnerType(holder) ?? holder);

        if(field.DeclaringType is null && (type as TupleType ?? (type as NamedTupleType)?.Underlying) is { } tuple)
        {
            var position = tuple.PositionalFields.TakeWhile(candidate => !ReferenceEquals(candidate, field)).Count();

            if(position == tuple.PositionalFields.Count && type is NamedTupleType named)
            {
                position = named.ElementNames.TakeWhile(name => name != field.Name).Count();
            }

            return position < tuple.PositionalFields.Count ? position : field;
        }

        return field;
    }

    private static Stands ElementRead(ElementReadExpression node, BodyView view)
    {
        if(view.StatementOf(node) is not TupleDeconstructionStatement deconstruction)
        {
            return view.StatementOf(node) is ForEachStatement ? Yielded(node, view) : Stands.Copy;
        }

        var position = deconstruction.ElementConversions.TakeWhile(conversion => !ReferenceEquals(conversion?.Operand, node)).Count();

        return position < deconstruction.ElementConversions.Count
            ? Field(Operand(deconstruction.Initializer, view) with { First = [] }, position, node.Type, view)
            : Stands.Copy;
    }

    private static CallReceiver? ReceiverOf(Expression? written, BodyView view)
    {
        return written is null ? null : new CallReceiver(Operand(written, view), written, written.Type);
    }

    private static CallReceiver? ThisOf(bool isStatic, IMistType? declaring, object at, BodyView view)
    {
        return isStatic || declaring is null || !view.IsOwnedValue(declaring) ? null : new CallReceiver(Stands.Of(BodyView.ThisPlace), at, declaring);
    }
}