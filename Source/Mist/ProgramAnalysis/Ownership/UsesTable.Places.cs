using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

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

    private static Stands Held(object node, LocalVariable local, BodyView view)
    {
        return view.IsOwnedValue(local.Type) || TaskResult.Awaits(local.Type) ? Stands.Of(Named(node, new Place(local), view)) : Stands.Copy;
    }

    private static Stands OfThis(Expression node, object slot, bool isStatic, IMistType? holder, BodyView view)
    {
        return isStatic || holder is null || !view.IsOwnedValue(holder)
            ? Stands.Copy
            : Field(node, Stands.Of(Named(node, BodyView.ThisPlace, view)), slot is Field field ? LocalStoragePath.Keys(holder, field) : [slot], node.Type, view);
    }

    private static Stands Field(object node, Stands holder, IReadOnlyList<object> keys, IMistType type, BodyView view)
    {
        if(keys is [int] && !holder.Alternatives.IsDefault)
        {
            var projected = Either(holder.Alternatives.Select(operand => Field(node, operand, keys, type, view)), keepCopyPlaces: true);
            return projected with { First = holder.First };
        }

        if(keys is [int position] && !holder.Elements.IsDefault && position < holder.Elements.Length)
        {
            return holder.Elements[position] with { First = holder.First };
        }

        Place project(Place place)
        {
            return Named(node, keys.Aggregate(place, (at, key) => at.Field(key)), view);
        }

        return holder.Places.IsEmpty
            ? Stands.Copy
            : new Stands(
                view.IsOwnedValue(type) ? StandsAs.Places : StandsAs.Copy,
                [.. holder.Places.Select(project)],
                holder.First)
            {
                ReadPlaces = [.. holder.ReadPlaces.Select(project)],
            };
    }

    private static Stands Accessed(MemberAccessExpression node, BodyView view)
    {
        return node.Member switch
        {
            FieldResult { Field: var field } when Operand(node.Receiver, view) is var holder
                => holder.As == StandsAs.Copy && !HeldInPlace(node.Receiver.Type)
                    ? Stands.Copy
                    : Field(node, holder, LocalStoragePath.Keys(Inner(node.Receiver.Type), field), node.Type, view),
            PropertyResult => Yielded(node, view),
            _ => Stands.Nothing,
        };
    }

    private static ImmutableArray<Call> Accessing(MemberAccessExpression node, BodyView view)
    {
        return node.Member switch
        {
            FieldResult => Reading(node, view),
            PropertyResult { Property: var property }
                => CallOf(property, view.Signatures.OfGetter(property), ReceiverOf(node.Receiver, view), [], node, view, new CallResult(node, node.Type)),
            _ => [],
        };
    }

    private static ImmutableArray<Call> Reading(Expression node, BodyView view)
    {
        var stands = Operand(node, view);

        return stands.As != StandsAs.Copy || stands.Places.IsEmpty || IsNamed(node, view) ? [] : [new Call { Uses = Takes.Location(stands, UseAction.Read, node, view) }];
    }

    private static bool IsNamed(Expression node, BodyView view)
    {
        return view.Taker(node) switch
        {
            MemberAccessExpression { Member: FieldResult } => HeldInPlace(node.Type),
            MemberAccessExpression or ExtensionPropertyAccessExpression => RunsInPlace(node.Type),
            IndexExpression index => ReferenceEquals(index.Receiver, node) && RunsInPlace(node.Type),
            LocalDeclarationStatement { Local.IsRef: true } or ReturnStatement { IsRef: true } => true,
            _ => SlotOf(node, view) is { Parameter.Modifier.IsRef: true },
        };
    }

    private static IMistType Inner(IMistType type)
    {
        return OwnedTypes.Unwrapped(OptionalUnion.InnerType(type) ?? type);
    }

    private static bool RunsInPlace(IMistType? type)
    {
        return type is not null && OwnedTypes.IsValue(Inner(type));
    }

    private static bool HeldInPlace(IMistType type)
    {
        return RunsInPlace(type) || Inner(type) is ITupleType;
    }

    private static Stands ElementRead(ElementReadExpression node, BodyView view)
    {
        if(view.StatementOf(node) is not TupleDeconstructionStatement deconstruction)
        {
            return view.StatementOf(node) is ForEachStatement ? Yielded(node, view) : Stands.Copy;
        }

        var position = deconstruction.ElementConversions.TakeWhile(conversion => !ReferenceEquals(conversion?.Operand, node)).Count();

        return position < deconstruction.ElementConversions.Count
            ? Field(node, Operand(deconstruction.Initializer, view) with { First = [] }, [position], node.Type, view)
            : Stands.Copy;
    }

    private static CallReceiver? ReceiverOf(Expression? written, BodyView view)
    {
        return written is null ? null : new CallReceiver(Operand(written, view), written, written.Type);
    }

    private static CallReceiver? ThisOf(bool isStatic, IMistType? declaring, object at, BodyView view)
    {
        return isStatic || declaring is null || !view.IsOwnedValue(declaring) ? null : new CallReceiver(Stands.Of(Named(at, BodyView.ThisPlace, view)), at, declaring);
    }
}