using Mist.ProgramAnalysis.Content;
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

internal static class ExchangeDecision
{
    public static string? NotAnOperand(Expression operand, bool byReference = false)
    {
        if(InvalidPath(operand) is { } reason)
        {
            return reason;
        }

        return SourcePlace.Of(operand) switch
        {
            { Site.Type: SpreadType, Field: { } element, Receiver: not null } when !byReference => Undetermined(element),
            { Property: { } property } => $"property '{property.Name}'",
            { Extension: { } property } => $"extension property '{property.Name}'",
            { Index: { } index, IntrinsicElement: false } => $"the indexer of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            { Call.Method: { } method } => $"the result of '{method.Name}'",
            { Call: not null } => "the result of a call",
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

        return StorageLocations.NotAssignable(slot) ?? (SourcePlace.Normalized(slot).Receiver is { } receiver ? Unnamed(receiver) : null);
    }

    /// <summary>
    /// The auto-property whose backing slot <paramref name="slot"/> names.
    /// </summary>
    public static Property? ReplacedProperty(Expression slot)
    {
        var property = SourcePlace.Normalized(slot).Property;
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
        return PlaceIdentity.SameLocation(left, right);
    }

    public static bool Holds(Expression holder, Expression held)
    {
        return PlaceIdentity.Holds(holder, held);
    }

    public static bool ReceiverReachedThroughSource(Expression receiver, Expression source, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(source.Type, clones) && !SameLocation(receiver, source) && Holds(source, receiver);
    }

    private static string Undetermined(Field element)
    {
        return $"element '{element.Name}', which depends on a pack of unknown length";
    }

    private static bool InPackedStorage(Expression operand)
    {
        return PackedComponents.Written(SourcePlace.Normalized(operand).Site!) is not null;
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
        var current = SourcePlace.Normalized(operand);
        while(current.Site is MemberAccessExpression or IndexExpression && current.Receiver is { } receiver)
        {
            if(current.Conditional)
            {
                return "a conditional access";
            }

            if(current.Field is { StorageSource: { } pack, StorageElementIndex: { } position } element && DependsOnOpenPack(receiver.Type, pack, position))
            {
                return Undetermined(element);
            }

            current = SourcePlace.Normalized(receiver);
        }

        return null;
    }

    private static string? Unnamed(Expression operand)
    {
        var place = SourcePlace.Of(operand);
        while((place.Field is not null || place.IntrinsicElement) && place.Receiver is { } receiver)
        {
            place = SourcePlace.Of(receiver);
        }

        return place.Local is not null || place.Self || place.Field is not null || place.Backing is not null
            || place.Site is TypeReferenceExpression or ErrorExpression or UnresolvedExpression
            ? null
            : $"storage reached through {StorageLocations.NotALocation(place.Site!) ?? "a computed value"}";
    }

}