using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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

    private static Stands Held(object node, LocalVariable local, BodyView view)
    {
        if(view.IsOwnedValue(local.Type) || TaskResult.Awaits(local.Type))
        {
            return Stands.Of(Named(node, new Place(local), view));
        }

        return TrackedCopy(node, local.Type, local, view);
    }

    private static Stands TrackedCopy(object node, IMistType type, object root, BodyView view)
    {
        return TracksStorage(type) || (LendingConvention.Located(type) && HoldsLease(root, view))
            ? CopyAt(node, new Place(root), view)
            : Stands.Copy;
    }

    private static bool TracksStorage(IMistType type)
    {
        return LendingConvention.LocatedStruct(type) || (type is UnionType union && union.Constituents.Any(LendingConvention.LocatedStruct));
    }

    private static bool HoldsLease(object root, BodyView view)
    {
        return root is LocalVariable local && Lends(view.TierOf(local)) is not null && LocalTiers.LendsComposite(local, name => BoundFromLease(name, view));
    }

    internal static bool BoundFromLease(LocalVariable name, BodyView view)
    {
        return name is { Parameter: null, IsRef: false } && BodyTiers.Written(name) is null && LocalTiers.Composite(name.Type)
            && view.DeclarationOf(name) is Pattern pattern
            && Scrutinee(pattern, view).Stands.Places.Any(place => HoldsLease(place.Root, view));
    }

    private static bool Located(LocalVariable local, BodyView view)
    {
        return LocalTiers.Located(local, name => BoundFromLease(name, view));
    }

    private static Stands CopyAt(object node, Place place, BodyView view)
    {
        return Stands.Copy with { Places = [Named(node, place, view)] };
    }

    private static Stands StoredCopy(Expression node, BodyView view, Stands fallback)
    {
        return TracksStorage(node.Type) ? LentStorage(node, view, fallback) : fallback;
    }

    private static Stands LentStorage(Expression node, BodyView view, Stands fallback)
    {
        return LenderStorage.Of(node) is { Place: var place } ? CopyAt(node, place, view) : fallback;
    }

    private static Stands ReceiverStorage(object node, IMistType type, BodyView view)
    {
        return view.IsOwnedValue(type) ? Stands.Of(Named(node, BodyView.ThisPlace, view))
            : TrackedCopy(node, type, BodyView.ThisRoot, view);
    }

    private static Stands OfThis(Expression node, object slot, bool isStatic, IMistType? holder, BodyView view)
    {
        if(isStatic || holder is null || (!view.IsOwnedValue(holder) && !LendingConvention.LocatedStruct(holder)))
        {
            return StoredCopy(node, view, Stands.Copy);
        }

        return Field(node, Stands.Of(Named(node, BodyView.ThisPlace, view)), slot is Field field ? LocalStoragePath.Keys(holder, field) : [slot], node.Type, view);
    }

    private static Stands Field(object node, Stands holder, IReadOnlyList<object> keys, IMistType type, BodyView view)
    {
        return holder.Places.IsEmpty
            ? Stands.Copy
            : new Stands(
                view.IsOwnedValue(type) || (type is IQualifiedType && keys is [var key] && BorrowedElements.ProjectedLease(key) is not null) ? StandsAs.Places : StandsAs.Copy,
                [.. holder.Places.Select(place => Named(node, keys.Aggregate(place, (at, key) => at.Field(key)), view))],
                holder.First);
    }

    private static Stands Accessed(MemberAccessExpression node, BodyView view)
    {
        return node.Member switch
        {
            _ when node.MovesReceiver => Operand(node.Receiver, view),
            FieldResult { Field.Modifiers.IsStatic: true } => StoredCopy(node, view, Stands.Copy),
            FieldResult { Field: var field } when Operand(node.Receiver, view) is var holder
                && (holder.As != StandsAs.Copy || (!holder.Places.IsEmpty && HeldInPlace(node.Receiver.Type)))
                => Field(node, holder, LocalStoragePath.Keys(Inner(node.Receiver.Type), field), node.Type, view),
            FieldResult => StoredCopy(node, view, Stands.Copy),
            PropertyResult { Property: { IsProjectedStorage: true } property } => Field(node, Operand(node.Receiver, view), [property], node.Type, view),
            PropertyResult => Yielded(node, view),
            _ => Stands.Nothing,
        };
    }

    private static ImmutableArray<Call> Accessing(MemberAccessExpression node, BodyView view)
    {
        return node.Member switch
        {
            _ when node.MovesReceiver => [],
            FieldResult or PropertyResult { Property.IsProjectedStorage: true } => Reading(node, view),
            TypeResult when SlotReads.Parameter(node) is not null && view.IsOwnedValue(node.Receiver.Type)
                => [new Call { Uses = Takes.By(Operand(node.Receiver, view), UseAction.Read, node.Receiver, view) }],
            PropertyResult { Property: var property }
                => CallOf(property, view.Signatures.OfGetter(property), ReceiverOf(node.Receiver, view, node.BoundReceiverType), [], node, view, new CallResult(node, node.Type)),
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
            MemberAccessExpression or ExtensionPropertyAccessExpression or SpreadSourceExpression => RunsInPlace(node.Type),
            IndexExpression index => ReferenceEquals(index.Receiver, node) && RunsInPlace(node.Type),
            LocalDeclarationStatement { Local.IsRef: true } or RefRebindStatement or ReturnStatement { IsRef: true } => true,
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

    private static CallReceiver? ReceiverOf(Expression? written, BodyView view, IMistType? boundType = null)
    {
        return written is null ? null : new CallReceiver(Operand(written, view), written, written.Type, boundType);
    }

    private static CallReceiver? ThisOf(bool isStatic, IMistType? declaring, object at, BodyView view)
    {
        if(isStatic || declaring is null)
        {
            return null;
        }

        var storage = ReceiverStorage(at, declaring, view);
        return storage.Places.IsEmpty ? null : new CallReceiver(storage, at, declaring);
    }
}