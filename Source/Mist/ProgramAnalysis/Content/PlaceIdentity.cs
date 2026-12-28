using Mist.ProgramAnalysis.Rules;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class PlaceIdentity
{
    public static bool SameLocation(Expression left, Expression right, IReadOnlyDictionary<LocalVariable, Expression>? bindings = null)
    {
        var first = Resolve(left, bindings);
        var second = Resolve(right, bindings);
        if(StaticField(first) is var (one, oneHolder) && StaticField(second) is var (other, otherHolder))
        {
            return ReferenceEquals(one, other)
                && (ReferenceEquals(oneHolder, otherHolder) || (oneHolder is not null && otherHolder is not null && Assignability.Identical(oneHolder, otherHolder)));
        }

        if(Element(first) is var (pack, position) && Element(second) is var (otherPack, otherPosition))
        {
            return position == otherPosition && SameLocation(pack, otherPack, bindings);
        }

        return (first, second) switch
        {
            ({ Local: { } a }, { Local: { } b }) => ReferenceEquals(a, b),
            ({ Self: true }, { Self: true }) => true,
            ({ Site: TypeReferenceExpression a }, { Site: TypeReferenceExpression b }) => ReferenceEquals(a.ReferencedType, b.ReferencedType),
            ({ Backing: { } a }, { Backing: { } b }) => ReferenceEquals(a, b),
            ({ Field: { } a }, { Field: { } b }) => ReferenceEquals(a, b) && ((first.OnSelf && second.OnSelf)
                || (first.Receiver is { } x && second.Receiver is { } y && SameLocation(x, y, bindings))),
            ({ IntrinsicElement: true, Index: { } a }, { IntrinsicElement: true, Index: { } b })
                => SameIndex(a.Index, b.Index) && SameLocation(a.Receiver, b.Receiver, bindings),
            _ => false,
        };
    }

    public static SourcePlace Resolve(Expression operand, IReadOnlyDictionary<LocalVariable, Expression>? bindings)
    {
        var place = SourcePlace.Normalized(operand);
        return bindings is not null && place.Local is { } local && bindings.TryGetValue(local, out var referent)
            ? SourcePlace.Normalized(referent) : place;
    }

    public static bool Holds(Expression holder, Expression held)
    {
        var current = held;

        while(Receiver(current) is { } receiver)
        {
            current = receiver;
            if(SameLocation(holder, current))
            {
                return true;
            }
        }

        return false;
    }

    private static (Expression Pack, int Position)? Element(SourcePlace operand)
    {
        return operand switch
        {
            { Site: FieldReferenceExpression named, Field: { StorageSource: { } pack, StorageElementIndex: { } position } }
                => (new FieldReferenceExpression(named.Node, pack) { ImplicitReceiver = named.ImplicitReceiver }, position),
            { Site: MemberAccessExpression { Member: FieldResult found } access, Field: { StorageSource: { } pack, StorageElementIndex: { } position } }
                => (new MemberAccessExpression(access.Node, access.Receiver, pack.Name, pack.Type, member: found with { Field = pack }), position),
            { Field: { } selected, Receiver: { Type: ITupleType } tuple } when LocalStoragePath.Keys(tuple.Type, selected) is [int position] => (tuple, position),
            _ => null,
        };
    }

    private static Expression? Receiver(Expression operand)
    {
        return SourcePlace.Normalized(operand) switch
        {
            var element when Element(element) is var (pack, _) => pack,
            { Field.Modifiers.IsStatic: false, Receiver: { } receiver } => receiver,
            { IntrinsicElement: true, Receiver: var receiver } => receiver,
            _ => null,
        };
    }

    private static (Field Field, IMistType? Holder)? StaticField(SourcePlace operand)
    {
        return operand.Field is { Modifiers.IsStatic: true } field
            ? (field, operand.Receiver is TypeReferenceExpression named ? Own(named.ReferencedType) : field.DeclaringType)
            : null;
    }

    private static IMistType Own(IMistType holder)
    {
        return holder is ConstructedType { Definition: MemberType definition, TypeArguments: var arguments }
            && arguments.SequenceEqual(definition.TypeParametersList)
                ? definition
                : holder;
    }

    private static bool SameIndex(Expression left, Expression right)
    {
        var a = PlaceIndex.Of(SourcePlace.Normalized(left).Site!);
        var b = PlaceIndex.Of(SourcePlace.Normalized(right).Site!);
        return a.FromEnd == b.FromEnd && (a.Constant is { } value && b.Constant == value || (a.Offset, b.Offset) switch
        {
            (LiteralExpression x, LiteralExpression y) => x.Value is not null && Equals(x.Value, y.Value),
            (LocalReferenceExpression x, LocalReferenceExpression y) => ReferenceEquals(x.Local, y.Local),
            _ => false,
        });
    }
}