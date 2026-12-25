using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Types;

internal sealed class AssociatedType(
    TypeParameter receiver, TypeSlot slot, IMistType closing, IReadOnlyList<IMistType> arguments)
    : TypeParameter(Spelling(receiver, slot, arguments), slot.Ordinal, receiver.Scope, receiver.DeclaringType)
{
    public TypeParameter Receiver { get; } = receiver;

    public TypeSlot Slot { get; } = slot;

    public IMistType Closing { get; } = closing;

    public IReadOnlyList<IMistType> Arguments { get; } = arguments;

    /// <summary>
    /// One type fills the slot at every closing the receiver reaches it through, so the constraints of the others follow
    /// those of <see cref="Closing"/>, which keep the order the slot declares them in.
    /// </summary>
    public override List<TypeParameterConstraint> ConstraintsList
    {
        get
        {
            var own = Closed();
            foreach(var constraint in AtOtherClosings())
            {
                if(!own.Exists(each => IsSame(each, constraint)))
                {
                    own.Add(constraint);
                }
            }

            return own;
        }
    }

    private List<TypeParameterConstraint> Closed()
    {
        var substitution = TypeSubstitution.ForReceiver(Closing as ConstructedType)
            .Extend(TypeSubstitution.ForParameters(Slot.TypeParametersList, Arguments)).Extend(Siblings());

        return [.. Slot.ConstraintsList.Select(constraint => constraint switch
        {
            TypeConstraint type => new TypeConstraint(substitution.Apply(type.ConstraintType, interner: null)),
            ConstructorConstraint constructor => new ConstructorConstraint(
                [.. constructor.ParameterTypes.Select(type => substitution.Apply(type, interner: null))]),
            _ => constraint,
        })];
    }

    private IEnumerable<TypeParameterConstraint> AtOtherClosings()
    {
        if(Arguments.Count > 0 || Closing is not ConstructedType
            || !Slot.ConstraintsList.Exists(constraint => constraint is TypeConstraint or ConstructorConstraint { ParameterTypes.Count: > 0 }))
        {
            return [];
        }

        var closings = TypeSlots.Through(Receiver, interner: null).Where(reached => ReferenceEquals(reached.Slot, Slot)).Select(reached => reached.Closing).ToList();
        return closings.Count > 1 && closings.Exists(closing => ConversionRelation.IsIdentity(closing, Closing))
            ? closings.Where(closing => !ConversionRelation.IsIdentity(closing, Closing))
                .SelectMany(closing => new AssociatedType(Receiver, Slot, closing, []).Closed())
            : [];
    }

    private static bool IsSame(TypeParameterConstraint left, TypeParameterConstraint right)
    {
        return (left, right) switch
        {
            (TypeConstraint first, TypeConstraint second) => ReferenceEquals(first.ConstraintType, second.ConstraintType)
                || ConversionRelation.IsIdentity(first.ConstraintType, second.ConstraintType),
            (ConstructorConstraint first, ConstructorConstraint second) => first.ParameterTypes.Count == second.ParameterTypes.Count
                && first.ParameterTypes.Zip(second.ParameterTypes).All(pair => ReferenceEquals(pair.First, pair.Second) || ConversionRelation.IsIdentity(pair.First, pair.Second)),
            _ => left.Kind == right.Kind && left is not (TypeConstraint or ConstructorConstraint) && right is not (TypeConstraint or ConstructorConstraint),
        };
    }

    private TypeSubstitution Siblings()
    {
        if(!Slot.ConstraintsList.Exists(constraint => constraint is TypeConstraint { ConstraintType: ConstructedType or TypeSlot } or ConstructorConstraint { ParameterTypes.Count: > 0 }))
        {
            return TypeSubstitution.Empty;
        }

        var siblings = (Slot.DeclaringType as AbstractType)?.TypeSlotsList.Where(slot => !ReferenceEquals(slot, Slot)).ToList<TypeParameter>() ?? [];
        return TypeSubstitution.ForParameters(siblings, siblings.ConvertAll(slot => new AssociatedType(Receiver, (TypeSlot)slot, Closing, [])));
    }

    private static string Spelling(TypeParameter receiver, TypeSlot slot, IReadOnlyList<IMistType> arguments)
    {
        var name = $"{receiver.Name}.{StripArity(slot.Name)}";
        return arguments.Count == 0 ? name : $"{name}<{string.Join(", ", arguments.Select(argument => argument.Name))}>";
    }
}