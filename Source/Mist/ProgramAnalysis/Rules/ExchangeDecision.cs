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

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// What an exchange operator's operands are (ownership-v3 Requirements 8.2 to 8.4), judged from their shape alone. An
/// operand must be named from this scope, so a property, an indexer or a call is refused even when it returns by
/// reference, and so is a conditional access, which names no location when its receiver is void. Two operands are the
/// same location only when that follows from their shape: an index is compared only when both are one literal or one
/// local, a ref local is compared as itself, and a static field is one location per construction of its type.
/// </summary>
internal static class ExchangeDecision
{
    public static string? NotAnOperand(Expression operand, bool byReference = false)
    {
        if(InvalidPath(operand) is { } reason)
        {
            return reason;
        }

        return operand switch
        {
            MemberAccessExpression { Type: SpreadType, Member: FieldResult { Field: var element } } when !byReference => Undetermined(element),
            PropertyReferenceExpression { Property: var property } => $"property '{property.Name}'",
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => $"property '{property.Name}'",
            ExtensionPropertyAccessExpression { Property: var property } => $"extension property '{property.Name}'",
            IndexExpression index when !IsElement(index) => $"the indexer of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            InvocationExpression { Method: { } method } => $"the result of '{method.Name}'",
            InvocationExpression => "the result of a call",
            _ => StorageLocations.NotAssignable(operand) ?? Unnamed(operand),
        };
    }

    /// <summary>
    /// What a replace refuses as its slot. It takes an auto-property as well as an operand (ownership-v3 Requirement 8.5),
    /// because both accessors reach the one backing slot; <see cref="AccessorAnalyzer"/> judges whether each may be used here.
    /// </summary>
    public static string? NotReplaceable(Expression slot)
    {
        if(ReplacedProperty(slot) is null || InvalidPath(slot) is not null)
        {
            return NotAnOperand(slot);
        }

        return StorageLocations.NotAssignable(slot) ?? (Normalized(slot) is MemberAccessExpression { Receiver: var receiver } ? Unnamed(receiver) : null);
    }

    /// <summary>
    /// The auto-property whose backing slot <paramref name="slot"/> names.
    /// </summary>
    public static Property? ReplacedProperty(Expression slot)
    {
        var property = Normalized(slot) switch
        {
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            _ => null,
        };
        return property is
        {
            Getter.IsAuto: true,
            Setter.IsAuto: true,
            DeclaringType: ConcreteType { IsIntrinsic: false },
            Modifiers: { IsIntrinsic: false, IsRef: false, IsClrProjected: false },
            ProjectedParameter: null,
            StorageSource: null,
        } ? property : null;
    }

    /// <summary>
    /// A swap in ordinary storage passes two references and never writes their type, so it works even where the type is a
    /// spread. A replacement, a take and an exchange in packed storage must write it, and a spread is no C# type.
    /// </summary>
    public static bool IsByReference(object node)
    {
        return node is SwapExpression swap && !InPackedStorage(swap.Left) && !InPackedStorage(swap.Right);
    }

    public static IReadOnlyList<(Expression Operand, string Action, string Symbol)> Operands(object node)
    {
        return node switch
        {
            SwapExpression swap => [(swap.Left, "swap", ":=:"), (swap.Right, "swap", ":=:")],
            ReplaceExpression { IsTake: true } take => [(take.Slot, "take from", ":=")],
            ReplaceExpression replace => [(replace.Slot, "replace", "=:")],
            AssignmentExpression assignment when Exchanges.TakeOf(assignment) is not null => [(assignment.Target, "take into", ":=")],
            _ => [],
        };
    }

    public static bool SameLocation(Expression left, Expression right)
    {
        var (first, second) = (Normalized(left), Normalized(right));

        if(StaticField(first) is var (one, oneHolder) && StaticField(second) is var (other, otherHolder))
        {
            return ReferenceEquals(one, other)
                && (ReferenceEquals(oneHolder, otherHolder) || (oneHolder is not null && otherHolder is not null && Assignability.Identical(oneHolder, otherHolder)));
        }

        if(Element(first) is var (pack, position) && Element(second) is var (otherPack, otherPosition))
        {
            return position == otherPosition && SameLocation(pack, otherPack);
        }

        return (first, second) switch
        {
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            (ThisExpression, ThisExpression) => true,
            (TypeReferenceExpression a, TypeReferenceExpression b) => ReferenceEquals(a.ReferencedType, b.ReferencedType),
            (BackingFieldReferenceExpression a, BackingFieldReferenceExpression b) => ReferenceEquals(a.Property, b.Property),
            (MemberAccessExpression { Member: FieldResult a } x, MemberAccessExpression { Member: FieldResult b } y)
                => ReferenceEquals(a.Field, b.Field) && SameLocation(x.Receiver, y.Receiver),
            (FieldReferenceExpression a, FieldReferenceExpression b) => ReferenceEquals(a.Field, b.Field),
            (FieldReferenceExpression a, MemberAccessExpression { Member: FieldResult b, Receiver: ThisExpression }) => ReferenceEquals(a.Field, b.Field),
            (MemberAccessExpression { Member: FieldResult a, Receiver: ThisExpression }, FieldReferenceExpression b) => ReferenceEquals(a.Field, b.Field),
            (IndexExpression a, IndexExpression b) when IsElement(a) && IsElement(b)
                => SameIndex(a.Index, b.Index) && SameLocation(a.Receiver, b.Receiver),
            _ => false,
        };
    }

    public static bool Holds(Expression holder, Expression held)
    {
        var current = Normalized(held);

        while(Receiver(current) is { } receiver)
        {
            current = Normalized(receiver);
            if(SameLocation(holder, current))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ReceiverReachedThroughSource(Expression receiver, Expression source, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(source.Type, clones) && !SameLocation(receiver, source) && Holds(source, receiver);
    }

    private static (Expression Pack, int Position)? Element(Expression operand)
    {
        return operand switch
        {
            FieldReferenceExpression { Field: { StorageSource: { } pack, StorageElementIndex: { } position } } named
                => (new FieldReferenceExpression(named.Node, pack) { ImplicitReceiver = named.ImplicitReceiver }, position),
            MemberAccessExpression { Member: FieldResult { Field: { StorageSource: { } pack, StorageElementIndex: { } position } } found } access
                => (new MemberAccessExpression(access.Node, access.Receiver, pack.Name, pack.Type, member: found with { Field = pack }), position),
            MemberAccessExpression { Member: FieldResult found, Receiver: var tuple } when tuple.Type is ITupleType
                && LocalStoragePath.Keys(tuple.Type, found.Field) is [int position] => (tuple, position),
            _ => null,
        };
    }

    private static string Undetermined(Field element)
    {
        return $"element '{element.Name}', which depends on a pack of unknown length";
    }

    private static bool InPackedStorage(Expression operand)
    {
        return PackedComponents.Written(Normalized(operand)) is not null;
    }

    private static bool DependsOnOpenPack(IMistType holder, Field pack, int position)
    {
        return holder is ConstructedType { Definition: IHasTypeParameters definition } receiver
            && pack.Type is TupleType { ElementTypes: [SpreadType { Operand: TypeParameter declared }] }
            && definition.TypeParametersList.Contains(declared)
            && TypeSubstitution.ForReceiver(receiver).Apply(pack.Type, interner: null) is TupleType held
            && held.ElementTypes.Take(Math.Min(position + 1, held.ElementTypes.Count - 1)).Any(element => element is SpreadType { Operand: TypeParameter { PackLength: null } });
    }

    private static string? InvalidPath(Expression operand)
    {
        var current = Normalized(operand);

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { IsConditional: true }:
                    return "a conditional access";
                case MemberAccessExpression { Member: FieldResult { Field: { StorageSource: { } pack, StorageElementIndex: { } position } element }, Receiver.Type: var holder }
                    when DependsOnOpenPack(holder, pack, position):
                    return Undetermined(element);
                case MemberAccessExpression access:
                    current = Normalized(access.Receiver);
                    continue;
                case IndexExpression index:
                    current = Normalized(index.Receiver);
                    continue;
                default:
                    return null;
            }
        }
    }

    private static Expression? Receiver(Expression operand)
    {
        return Normalized(operand) switch
        {
            var element when Element(element) is var (pack, _) => pack,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver } => receiver,
            IndexExpression element when IsElement(element) => element.Receiver,
            _ => null,
        };
    }

    private static string? Unnamed(Expression operand)
    {
        var root = operand;

        while(root is MemberAccessExpression { Member: FieldResult } || (root is IndexExpression element && IsElement(element)))
        {
            root = root is MemberAccessExpression access ? access.Receiver : ((IndexExpression)root).Receiver;
        }

        return root is LocalReferenceExpression or ThisExpression or FieldReferenceExpression or BackingFieldReferenceExpression
            or TypeReferenceExpression or ErrorExpression or UnresolvedExpression
            ? null
            : $"storage reached through {StorageLocations.NotALocation(root) ?? "a computed value"}";
    }

    private static bool IsElement(IndexExpression index)
    {
        return index.Indexer is null && StorageLocations.HoldsElements(index.Receiver.Type);
    }

    private static (Field Field, IMistType? Holder)? StaticField(Expression operand)
    {
        return operand switch
        {
            FieldReferenceExpression { Field: { Modifiers.IsStatic: true } field } => (field, field.DeclaringType),
            MemberAccessExpression { Member: FieldResult { Field: { Modifiers.IsStatic: true } field }, Receiver: var receiver }
                => (field, receiver is TypeReferenceExpression named ? Own(named.ReferencedType) : field.DeclaringType),
            _ => null,
        };
    }

    private static IMistType Own(IMistType holder)
    {
        return holder is ConstructedType { Definition: MemberType definition, TypeArguments: var arguments }
            && arguments.SequenceEqual(definition.TypeParametersList)
                ? definition
                : holder;
    }

    private static Expression Normalized(Expression operand)
    {
        return operand is ImplicitConversionExpression { Operator: null } conversion ? Normalized(conversion.Operand) : operand;
    }

    private static bool SameIndex(Expression left, Expression right)
    {
        return (Normalized(left), Normalized(right)) switch
        {
            (LiteralExpression a, LiteralExpression b) => a.Value is not null && Equals(a.Value, b.Value),
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            _ => false,
        };
    }
}