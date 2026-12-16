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

    public override List<TypeParameterConstraint> ConstraintsList
    {
        get
        {
            var substitution = TypeSubstitution.ForReceiver(Closing as ConstructedType)
                .Extend(TypeSubstitution.ForParameters(Slot.TypeParametersList, Arguments));

            return [.. Slot.ConstraintsList.Select(constraint => constraint switch
            {
                TypeConstraint type => new TypeConstraint(substitution.Apply(type.ConstraintType, interner: null)),
                ConstructorConstraint constructor => new ConstructorConstraint(
                    [.. constructor.ParameterTypes.Select(type => substitution.Apply(type, interner: null))]),
                _ => constraint,
            })];
        }
    }

    private static string Spelling(TypeParameter receiver, TypeSlot slot, IReadOnlyList<IMistType> arguments)
    {
        var name = $"{receiver.Name}.{StripArity(slot.Name)}";
        return arguments.Count == 0 ? name : $"{name}<{string.Join(", ", arguments.Select(argument => argument.Name))}>";
    }
}