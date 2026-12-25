using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The per-element members a spread declaration stands for: <c>public TArgs... Item;</c> names the
/// aggregate <c>Item</c> and one projection <c>Item1</c> .. <c>ItemN</c>.
/// <para>
/// FOUND ON DEMAND RATHER THAN DECLARED, because N is a property of each CONSTRUCTION, not of the
/// declaration, and the receiver is the only thing that knows it.
/// </para>
/// </summary>
internal static class SpreadProjection
{
    /// <summary>
    /// A projection is inherited like the aggregate it reads, so each base is searched too, closed by the
    /// one below it. A base answers only with an element whose position it can count to: one at or past a
    /// spread of a pack still open there has no width yet.
    /// </summary>
    public static LookupResult? Find(
        ConstructedType? receiver, MistType declaring, string memberName, BuilderContext context)
    {
        var construction = receiver;
        var inherited = false;

        for(var definition = declaring as ConcreteType; definition is not null; inherited = true)
        {
            if(construction is not null && Own(construction, definition, memberName, inherited, context) is { } found)
            {
                return found;
            }

            if(definition.BaseType is not { } baseType)
            {
                return null;
            }

            var closed = TypeSubstitution.ForReceiver(construction).Apply(baseType, context.ProgramModel.TypeInterner);
            construction = closed as ConstructedType;
            definition = (construction?.Definition ?? closed) as ConcreteType;
        }

        return null;
    }

    private static LookupResult? Own(
        ConstructedType receiver, ConcreteType declaring, string memberName, bool inherited, BuilderContext context)
    {
        foreach(var field in declaring.FieldsList)
        {
            if(Element(receiver, field.Name, field.Type, memberName, inherited, context) is { } element)
            {
                return new FieldResult(
                    new Field(memberName, element.Type, field.Ownership, field.Modifiers)
                    {
                        StorageSource = field,
                        StorageElementIndex = element.Index,
                    }, declaring, []);
            }
        }

        foreach(var property in declaring.PropertiesList)
        {
            if(Element(receiver, property.Name, property.Type, memberName, inherited, context) is { } element)
            {
                return new PropertyResult(
                    new Property(memberName, element.Type, property.Modifiers)
                    {
                        DeclaringType = property.DeclaringType,
                        StorageSource = property,
                        StorageElementIndex = element.Index,
                        Getter = property.Getter,
                        Setter = property.Setter,
                    },
                    declaring, []);
            }
        }

        return null;
    }

    /// <summary>
    /// An index outside the pack names nothing, so the ordinary "no such member" answer stands.
    /// </summary>
    private static (IMistType Type, int Index)? Element(
        ConstructedType receiver, string stem, IMistType declaredType, string memberName, bool inherited, BuilderContext context)
    {
        if(!SpreadMember.IsSpread(declaredType)
            || !SpreadProjectionName.TryGetIndex(stem, memberName, out var index))
        {
            return null;
        }

        var closed = TypeSubstitution.ForReceiver(receiver)
            .Apply(declaredType, context.ProgramModel.TypeInterner);

        var elementIndex = index - 1;
        return closed is TupleType tuple
            && index <= tuple.ElementTypes.Count
            && !(inherited && tuple.ElementTypes.Take(index).Any(element => element is SpreadType))
                ? (OneOf(tuple, elementIndex), elementIndex)
                : null;
    }

    public static IMistType OneOf(TupleType tuple, Field element)
    {
        return tuple.DeclaredIndex(element, null) is { } index ? OneOf(tuple, index) : element.Type;
    }

    public static IMistType OneElement(IMistType type)
    {
        return type is SpreadType { Operand: TypeParameter { IsPack: true } pack } ? pack.ElementAt(0) : type;
    }

    private static IMistType OneOf(TupleType tuple, int index)
    {
        var element = tuple.ElementTypes[index];
        return index + 1 == tuple.ElementTypes.Count || element is SpreadType { Operand: TypeParameter { PackLength: > 0 } } ? OneElement(element) : element;
    }

    /// <summary>
    /// Whether <see cref="Find"/> already closed the member's type by its receiver. Closing it again would read the
    /// element <c>Ts[0]</c> of a pack bound to <c>[int, Ts...]</c> as <c>int</c>.
    /// </summary>
    public static bool IsClosed(LookupResult found)
    {
        var (aggregate, element) = found switch
        {
            FieldResult { Field: { StorageSource: { } field } projected } => (field.Type, projected.Type),
            PropertyResult { Property: { StorageSource: { } property } projected } => (property.Type, projected.Type),
            _ => (null, null),
        };

        return element is not SpreadType && aggregate is TupleType { ElementTypes: [SpreadType { Operand: TypeParameter { PackLength: null } }] };
    }
}