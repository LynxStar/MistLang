using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed partial class TypeSubstitution
{
    public TypeSubstitution WithAssociatedTypes(IMistType? source, TypeInterner? interner)
    {
        if(source is not TypeParameter receiver)
        {
            return this;
        }

        var slots = new Dictionary<TypeParameter, IMistType>();
        foreach(var (slot, closing) in TypeSlots.Through(receiver, interner))
        {
            var reached = slot.DeclaringType is IHasTypeParameters { TypeParametersList.Count: > 0 } generic
                && generic.TypeParametersList.Any(bindings.ContainsKey)
                && closing is ConstructedType constructed
                    ? Construct(constructed.Definition, [.. generic.TypeParametersList.Select(parameter => Apply(parameter, interner))],
                        constructed.Enclosing, interner)
                    : closing;
            _ = slots.TryAdd(slot, TypeSlots.Reference(receiver, slot, reached, [], interner));
        }

        return Extend(new TypeSubstitution(slots));
    }

    /// <summary>
    /// The substitution a member selected on <paramref name="source"/> is read under. A default that a concrete type
    /// inherits is written in the slots of its abstract, which that type fills.
    /// </summary>
    public TypeSubstitution WithAssociatedTypes(IMistType? source, IOverload member, TypeInterner? interner)
    {
        var projected = WithAssociatedTypes(source, interner);
        if(member is not Method { Body: not null, DeclaringType: AbstractType definition } || Conformer(source) is not { } conformer)
        {
            return projected;
        }

        var fillers = new Dictionary<TypeParameter, IMistType>();
        foreach(var slot in AbstractInheritance.Reached([definition], interner).SelectMany(reached => reached.Definition.TypeSlotsList))
        {
            if(slot.TypeParametersList.Count == 0 && !projected.bindings.ContainsKey(slot) && TypeSlots.Close(slot, conformer, [], interner) is { } filler)
            {
                fillers[slot] = filler;
            }
        }

        return fillers.Count == 0 ? projected : projected.Extend(new TypeSubstitution(fillers));
    }

    internal static IMistType? Conformer(IMistType? source)
    {
        return source switch
        {
            IQualifiedType qualified => Conformer(qualified.ReferentType),
            RefinedType refined => Conformer(refined.BaseType),
            TypeParameter parameter => parameter.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => Conformer(constraint.ConstraintType)).FirstOrDefault(constraint => constraint is not null),
            ConcreteType or ConstructedType { Definition: ConcreteType } => source,
            _ => null,
        };
    }

    private IMistType? ApplyAssociatedType(IMistType type, TypeInterner? interner)
    {
        if(type is AssociatedType associated)
        {
            var receiver = Apply(associated.Receiver, interner);
            var arguments = associated.Arguments.Select(argument => Apply(argument, interner)).ToArray();
            if(!ReferenceEquals(receiver, associated.Receiver))
            {
                return TypeSlots.Close(associated, receiver, arguments, interner) ?? type;
            }

            var closing = Apply(associated.Closing, interner);
            return ReferenceEquals(closing, associated.Closing) && arguments.SequenceEqual(associated.Arguments, ReferenceEqualityComparer.Instance)
                ? associated : TypeSlots.Reference(associated.Receiver, associated.Slot, closing, arguments, interner);
        }

        if(type is ConstructedType { Definition: TypeSlot declaration } application
            && bindings.GetValueOrDefault(declaration) is AssociatedType projection)
        {
            return TypeSlots.Reference(projection.Receiver, declaration, projection.Closing,
                [.. application.TypeArguments.Select(argument => Apply(argument, interner))], interner);
        }

        return null;
    }
}