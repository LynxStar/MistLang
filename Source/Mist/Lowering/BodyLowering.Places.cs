using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    /// <summary>
    /// The storage an expression names, or null when it names none the spike handles. Reference hops on the way are
    /// read now, in order; hops through value types stay part of the place, since they are the same storage.
    /// </summary>
    private Place? PlaceOf(Expression expression)
    {
        switch(expression)
        {
            case LocalReferenceExpression { IsNarrowed: false } local:
                return new LocalPlace(local, LocalOf(local.Local));

            case ThisExpression when self is not null:
                return new LocalPlace(expression, self);

            case FieldReferenceExpression { Through: null } field when Stored(field.Field):
                return field.Field.Modifiers.IsStatic
                    ? new StaticPlace(field, field.Field, field.Type)
                    : self is null ? null : new MemberPlace(field, SelfHolder(field), field.Field, field.Type);

            case PropertyReferenceExpression { Through: null, BaseConstructions.Count: 0 } property when Stored(property.Property):
                return property.Property.Modifiers.IsStatic
                    ? new StaticPlace(property, property.Property, property.Type)
                    : self is null ? null : new MemberPlace(property, SelfHolder(property), property.Property, property.Type);

            case MemberAccessExpression { IsConditional: false, IsFailed: false, Captures.Count: 0, MovesReceiver: false } access:
                var member = access.Member switch
                {
                    FieldResult { BaseConstructions.Count: 0 } found when Stored(found.Field) => (object)found.Field,
                    PropertyResult { BaseConstructions.Count: 0 } found when Stored(found.Property) => found.Property,
                    _ => null,
                };

                if(member is null)
                {
                    return null;
                }

                if(NamesType(access.Receiver))
                {
                    return Static(member) ? new StaticPlace(access, member, access.Type) : null;
                }

                return Static(member) ? null : new MemberPlace(access, Holder(access.Receiver), member, access.Type);

            default:
                return null;
        }
    }

    /// <summary>
    /// Whether the expression names a type and so evaluates nothing: the receiver of a static member.
    /// </summary>
    private static bool NamesType(Expression expression)
    {
        return expression is TypeReferenceExpression or MemberAccessExpression { Member: TypeResult };
    }

    /// <summary>
    /// The property a read runs the getter of, with the expression it is read through, or null when the expression is
    /// no such read.
    /// </summary>
    private static (Property Property, Expression? Receiver)? Getter(Expression expression)
    {
        var (property, receiver) = expression switch
        {
            PropertyReferenceExpression { Through: null, BaseConstructions.Count: 0 } bare => (bare.Property, null),
            MemberAccessExpression
            {
                IsConditional: false, IsFailed: false, Captures.Count: 0, MovesReceiver: false, Member: PropertyResult { BaseConstructions.Count: 0 } found,
            } access => (found.Property, access.Receiver),
            _ => (null, null),
        };

        return property is not null && Runs(property) ? (property, receiver) : null;
    }

    /// <summary>
    /// Whether reading the property is a plain run of a getter declared on an ordinary class or struct.
    /// </summary>
    private static bool Runs(Property property)
    {
        return property is { Getter: not null, StorageSource: null, ProjectedParameter: null, DeclaringBlock: null, DeclaringType: ClassType or StructType }
            && !Generic(property.DeclaringType);
    }

    private Operation LowerGetter(Expression read, Property property, Expression? receiver)
    {
        if(property.Modifiers.IsStatic)
        {
            return new GetProperty(read, property, null, read.Type);
        }

        if(receiver is null && self is null)
        {
            return new Copy(read, Refused("call: instance member without a receiver", read.Type, read));
        }

        var holder = receiver is null ? SelfHolder(read) : Holder(receiver);
        Wrote(holder);
        return new GetProperty(read, property, holder, read.Type);
    }

    private static bool Static(object member)
    {
        return member is Field { Modifiers.IsStatic: true } or Property { Modifiers.IsStatic: true };
    }

    /// <summary>
    /// A field always is storage. A property is storage when both its accessors are the automatic ones, so reading and
    /// writing it runs no code of the program's.
    /// </summary>
    private static bool Stored(object member)
    {
        return member switch
        {
            Field { StorageSource: null, DeclaringType: ClassType or StructType } => true,
            Property
            {
                Getter.IsAuto: true, Setter: null or { IsAuto: true }, StorageSource: null, ProjectedParameter: null, IsSupplied: false,
                DeclaringBlock: null, DeclaringType: ClassType or StructType, UsesBackingField: false,
            } => true,
            _ => false,
        };
    }

    private Operand SelfHolder(object? origin)
    {
        return ClassOf(self!.Type) == TypeClass.Value ? new LocalPlace(origin, self) : new LocalValue(origin, self);
    }

    /// <summary>
    /// What a member is reached through: for a value type the receiver's own storage, and otherwise the reference the
    /// receiver evaluates to.
    /// </summary>
    private Operand Holder(Expression receiver)
    {
        if(!OptionalUnionIsUnit(receiver.Type))
        {
            _ = Supported(receiver.Type, "receiver");
        }

        if(ClassOf(receiver.Type) != TypeClass.Value)
        {
            return Value(receiver);
        }

        if(PlaceOf(receiver) is { } place)
        {
            return place;
        }

        // A value that is no place gets storage of its own; nothing else can see it.
        var temporary = Temporary(receiver.Type, receiver);
        Emit(new Declare(receiver, temporary, Lower(receiver)));
        return new LocalPlace(receiver, temporary);
    }

    private Operation LowerAssignment(AssignmentExpression assignment)
    {
        if(assignment.IsCoalescing)
        {
            return new Copy(assignment, Refused("assignment: coalescing", assignment.Type, assignment));
        }

        if(PlaceOf(assignment.Target) is not { } target)
        {
            return new Copy(assignment, Refused($"assignment: target {assignment.Target.GetType().Name}", assignment.Type, assignment));
        }

        _ = Supported(target.Type, "assigned place");
        var evaluated = new List<Evaluated> { Mark(target), Mark(Hold(Entering(assignment.Value, target.Type))) };
        var operands = Settle(evaluated);
        Emit(new Store(assignment, (Place)operands[0], operands[1]));
        Wrote(operands[0]);
        return new Copy(assignment, operands[1]);
    }

    /// <summary>
    /// <c>target op= value</c> and the increments: the target's place is found once, read, combined and written back.
    /// A postfix increment yields what was read; every other form yields what was written.
    /// </summary>
    private Operation LowerCompound(CompoundAssignmentExpression compound)
    {
        if(!BuiltIn(compound.Operator) || compound.AmbiguousOperators.Count > 0)
        {
            return new Copy(compound, Refused("operator: declared operator", compound.Type, compound));
        }

        if(!ReferenceEquals(compound.Target, compound.TargetRead) || compound.GuardsRemainder)
        {
            return new Copy(compound, Refused("compound assignment: guarded or re-read target", compound.Type, compound));
        }

        if(PlaceOf(compound.Target) is not { } target)
        {
            return new Copy(compound, Refused($"assignment: target {compound.Target.GetType().Name}", compound.Type, compound));
        }

        if(!TypeClasses.IsPrimitive(target.Type) || !TypeClasses.IsPrimitive(compound.Value.Type) || !Same(compound.ResultType, target.Type)
            || compound.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply))
        {
            return new Copy(compound, Refused($"compound assignment: {compound.OperatorKind} over {Describe(target.Type)}", compound.Type, compound));
        }

        var joins = TypeClasses.Is(target.Type, ProgramModel.WellKnownTypes.String);
        var evaluated = new List<Evaluated> { Mark(target) };
        var before = Hold(new Read(compound.Target, target));
        var value = Value(compound.Value);
        if(joins)
        {
            value = Text(value, compound.Value, target.Type);
        }
        else if(compound.ParameterTypes?.ElementAtOrDefault(1) is { } parameter)
        {
            value = Converted(value, compound.Value.Type, parameter, compound.Value);
        }

        var place = (Place)Settle(evaluated)[0];
        var after = Hold(new BinaryOperation(compound, joins ? BinaryOperatorKind.Concatenate : compound.OperatorKind, before, value, target.Type));
        Emit(new Store(compound, place, after));
        Wrote(place);
        return new Copy(compound, compound.IncrementForm == IncrementForm.Postfix ? before : after);
    }
}