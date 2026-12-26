using Mist.ProgramModel.Contracts.Types;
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
    private Place? PlaceOf(Expression expression, Operand? opened = null)
    {
        switch(expression)
        {
            case LocalReferenceExpression { IsNarrowed: false } local:
                return new LocalPlace(local, LocalOf(local.Local));

            case LocalReferenceExpression narrowed:
                var whole = new LocalPlace(narrowed, LocalOf(narrowed.Local));
                return Opens(whole) is { } held && Same(held, TypeOf(narrowed)) ? new PayloadPlace(narrowed, whole, TypeOf(narrowed)) : null;

            case ThisExpression when self is not null:
                return new LocalPlace(expression, self);

            case FieldReferenceExpression { Through: null } field when Stored(field.Field):
                return field.Field.Modifiers.IsStatic
                    ? new StaticPlace(field, field.Field, TypeOf(field), StaticHolder(field.Field.DeclaringType!, null, "access"))
                    : self is null || !Declares(self.Type, field.Field.DeclaringType) ? null : new MemberPlace(field, SelfHolder(field), field.Field, TypeOf(field));

            case PropertyReferenceExpression { Through: null, BaseConstructions.Count: 0 } property when Stored(property.Property):
                return property.Property.Modifiers.IsStatic
                    ? new StaticPlace(property, property.Property, TypeOf(property), StaticHolder(property.Property.DeclaringType!, null, "access"))
                    : self is null || !Declares(self.Type, property.Property.DeclaringType) ? null
                    : new MemberPlace(property, SelfHolder(property), property.Property, TypeOf(property));

            case MemberAccessExpression { IsFailed: false, Captures.Count: 0, MovesReceiver: false } access when access.IsConditional == opened is not null:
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
                    return Static(member) ? new StaticPlace(access, member, TypeOf(access), StaticHolder(DeclaringOf(member), access.Receiver, "access")) : null;
                }

                return Static(member) || !Declares(opened?.Type ?? TypeOf(access.Receiver), DeclaringOf(member)) ? null
                    : new MemberPlace(access, opened ?? Holder(access.Receiver), member, opened is null ? TypeOf(access) : Present(access));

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

    private static MemberType DeclaringOf(object member)
    {
        return (member as Field)?.DeclaringType ?? ((Property)member).DeclaringType!;
    }

    /// <summary>
    /// Whether the member is declared by the very type the value has, so the value's type arguments are the member's.
    /// A member reached through a base is closed by that base's arguments, which the holder's type does not say.
    /// </summary>
    private static bool Declares(IMistType holder, MemberType? declaring)
    {
        return declaring is not null && (Enclosing(declaring).Count == 0 || ReferenceEquals(TypeClasses.Declaration(holder), declaring));
    }

    private IMistType StaticHolder(MemberType declaring, Expression? named, string what)
    {
        var holder = Holder(declaring);
        var written = named switch
        {
            TypeReferenceExpression reference => Close(reference.ReferencedType),
            MemberAccessExpression { Member: TypeResult found } => Close(found.Type),
            _ => null,
        };
        if(written is not null && ReferenceEquals(TypeClasses.Declaration(written), declaring))
        {
            holder = written;
        }

        if(TypeClasses.Unaliased(holder) is ConstructedType)
        {
            _ = Supported(holder, "holder");
        }
        else if(Enclosing(declaring).Count > 0)
        {
            Refuse($"{what}: static member of a generic type no closing is known for");
        }

        return holder;
    }

    /// <summary>
    /// The property a read runs the getter of, with the expression it is read through, or null when the expression is
    /// no such read.
    /// </summary>
    private static (Property Property, Expression? Receiver)? Getter(Expression expression, bool conditional = false)
    {
        var (property, receiver) = expression switch
        {
            PropertyReferenceExpression { Through: null, BaseConstructions.Count: 0 } bare => (bare.Property, null),
            MemberAccessExpression
            {
                IsFailed: false, Captures.Count: 0, MovesReceiver: false, Member: PropertyResult { BaseConstructions.Count: 0 } found,
            } access when access.IsConditional == conditional => (found.Property, access.Receiver),
            _ => (null, null),
        };

        return property is not null && Runs(property) ? (property, receiver) : null;
    }

    /// <summary>
    /// Whether reading the property is a plain run of a getter declared on an ordinary class or struct.
    /// </summary>
    private static bool Runs(Property property)
    {
        return property is { Getter: not null, StorageSource: null, ProjectedParameter: null, DeclaringBlock: null, DeclaringType: ClassType or StructType };
    }

    private Operation LowerGetter(Expression read, Property property, Expression? receiver, Operand? opened = null)
    {
        var type = opened is null ? TypeOf(read) : Present((MemberAccessExpression)read);
        if(property.Modifiers.IsStatic)
        {
            return new GetProperty(read, property, null, type) { Holder = StaticHolder(property.DeclaringType!, receiver, "access") };
        }

        if(receiver is null && self is null)
        {
            return new Copy(read, Refused("call: instance member without a receiver", type, read));
        }

        if(!Declares(opened?.Type ?? (receiver is null ? self!.Type : TypeOf(receiver)), property.DeclaringType))
        {
            return new Copy(read, Refused("access: member of a generic type reached through a base", type, read));
        }

        var holder = opened ?? (receiver is null ? SelfHolder(read) : Holder(receiver));
        Wrote(holder);
        return new GetProperty(read, property, holder, type);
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
        var type = TypeOf(receiver);
        if(!OptionalUnionIsUnit(type))
        {
            _ = Supported(type, "receiver");
        }

        if(ClassOf(type) != TypeClass.Value)
        {
            return Value(receiver);
        }

        if(PlaceOf(receiver) is { } place)
        {
            MarkOwnership(receiver);
            return place;
        }

        // A value that is no place gets storage of its own; nothing else can see it.
        var temporary = Temporary(type, receiver);
        Emit(new Declare(receiver, temporary, Lower(receiver)));
        return new LocalPlace(receiver, temporary);
    }

    private Operation LowerAssignment(AssignmentExpression assignment)
    {
        if(assignment.IsCoalescing)
        {
            return LowerCoalescingAssignment(assignment);
        }

        var taken = assignment.Value is ReplaceExpression { IsTake: true } ? Value(assignment.Value) : null;
        if(PlaceOf(assignment.Target) is not { } target)
        {
            return new Copy(assignment, Refused($"assignment: target {assignment.Target.GetType().Name}", TypeOf(assignment), assignment));
        }

        _ = Supported(target.Type, "assigned place");
        var evaluated = new List<Evaluated> { Mark(target) };
        var incoming = taken is null ? Hold(Entering(assignment.Value, target.Type)) : Converted(taken, taken.Type, target.Type, assignment.Value);
        evaluated.Add(Mark(incoming));
        var operands = Settle(evaluated);
        Assign(assignment, (Place)operands[0], operands[1]);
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
            return new Copy(compound, Refused("operator: declared operator", TypeOf(compound), compound));
        }

        if(!ReferenceEquals(compound.Target, compound.TargetRead) || compound.GuardsRemainder)
        {
            return new Copy(compound, Refused("compound assignment: guarded or re-read target", TypeOf(compound), compound));
        }

        if(PlaceOf(compound.Target) is not { } target)
        {
            return new Copy(compound, Refused($"assignment: target {compound.Target.GetType().Name}", TypeOf(compound), compound));
        }

        if(!TypeClasses.IsPrimitive(target.Type) || !TypeClasses.IsPrimitive(TypeOf(compound.Value)) || !Same(Close(compound.ResultType), target.Type)
            || compound.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply))
        {
            return new Copy(compound, Refused($"compound assignment: {compound.OperatorKind} over {Describe(target.Type)}", TypeOf(compound), compound));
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
            value = Converted(value, TypeOf(compound.Value), Close(parameter), compound.Value);
        }

        var place = (Place)Settle(evaluated)[0];
        var after = Hold(new BinaryOperation(compound, joins ? BinaryOperatorKind.Concatenate : compound.OperatorKind, before, value, target.Type));
        Emit(new Store(compound, place, after));
        Wrote(place);
        return new Copy(compound, compound.IncrementForm == IncrementForm.Postfix ? before : after);
    }
}