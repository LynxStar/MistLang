using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// An associated type slot and what fills it: the nested type or alias on the conformer, or on a base
/// of it, with the slot's name and arity (associated-types glossary, Concrete_Type_Member). An alias
/// of no type parameters fills the slot with the type it stands for; a generic one fills it with
/// itself, the definition a use site expands over its own arguments. Held here rather than in the
/// backend's lift because both the lowering and the conformance rule ask the same question, and two
/// answers would drift.
/// </summary>
internal static class TypeSlots
{
    public static IEnumerable<IMistType> Reached(MemberType type)
    {
        foreach(var abstractBase in type.BaseAbstractTypes)
        {
            yield return abstractBase;
        }

        foreach(var conformance in (type as ConcreteType)?.ConformancesList ?? [])
        {
            yield return conformance.AbstractType;
        }
    }

    public static IEnumerable<(TypeSlot Slot, IMistType Closing)> Through(
        TypeParameter receiver, TypeInterner? interner, Action<AbstractType>? complete = null)
    {
        var roots = receiver.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType);
        foreach(var (closing, definition, _) in AbstractInheritance.Reached(roots, interner, complete))
        {
            foreach(var slot in definition.TypeSlotsList)
            {
                yield return (slot, closing);
            }
        }
    }

    public static AssociatedType Reference(
        TypeParameter receiver, TypeSlot slot, IMistType closing, IReadOnlyList<IMistType> arguments, TypeInterner? interner)
    {
        return interner?.GetOrCreateAssociatedType(receiver, slot, closing, arguments)
            ?? new AssociatedType(receiver, slot, closing, arguments);
    }

    public static IMistType? Close(AssociatedType type, IMistType receiver, IReadOnlyList<IMistType> arguments, TypeInterner? interner)
    {
        if(receiver is TypeParameter parameter)
        {
            foreach(var (slot, closing) in Through(parameter, interner))
            {
                if(ReferenceEquals(slot, type.Slot))
                {
                    return Reference(parameter, slot, closing, arguments, interner);
                }
            }

            return null;
        }

        var seen = new HashSet<ConcreteType>();
        var current = receiver;
        while(current is not null)
        {
            var constructed = current as ConstructedType;
            if((constructed?.Definition ?? current) is not ConcreteType concrete || !seen.Add(concrete))
            {
                break;
            }

            var substitution = TypeSubstitution.ForReceiver(constructed);
            if(DeclaredFiller(type.Slot, concrete) is { } filler)
            {
                return filler switch
                {
                    TypeAlias { AliasedType: { } aliased } alias => substitution
                        .Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, arguments)).Apply(aliased, interner),
                    MemberType nested when arguments.Count > 0 => TypeSubstitution.Construct(nested, arguments, constructed, interner),
                    _ => substitution.Apply(filler, interner),
                };
            }

            current = concrete.BaseType is { } inherited ? substitution.Apply(inherited, interner) : null;
        }

        return null;
    }

    public static IMistType? Filler(TypeSlot slot, MemberType conformer)
    {
        var filler = DeclaredFiller(slot, conformer);
        if(filler is TypeAlias { TypeParametersList.Count: 0 } alias)
        {
            return alias.AliasedType;
        }

        return filler ?? (conformer is ConcreteType { BaseType: MemberType inherited } ? Filler(slot, inherited) : null);
    }

    private static IMistType? DeclaredFiller(TypeSlot slot, MemberType conformer)
    {
        var name = MistType.StripArity(slot.Name);

        foreach(var nested in conformer.NestedTypes)
        {
            if(nested is MemberType member
                && MistType.StripArity(member.Name) == name
                && member.TypeParametersList.Count == slot.TypeParametersList.Count)
            {
                return member;
            }

            if(nested is TypeAlias { AliasedType: not null } alias
                && alias.TypeParametersList.Count == slot.TypeParametersList.Count
                && MistType.StripArity(alias.Name) == name)
            {
                return alias;
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="type"/>, written in the abstract <paramref name="closing"/> names, with every slot in it closed as
    /// <paramref name="conformer"/> fills it. Unlike <see cref="Closing"/> it closes a slot that has type parameters, at any depth.
    /// </summary>
    public static IMistType Applied(IMistType type, IMistType closing, ConcreteType conformer)
    {
        var self = new TypeParameter("Self", 0, conformer.Scope, conformer);
        self.ConstraintsList.Add(new TypeConstraint(closing));
        var projected = TypeSubstitution.Empty.WithAssociatedTypes(self, interner: null).Apply(type, interner: null);
        return TypeSubstitution.ForParameters([self], [conformer]).Apply(projected, interner: null);
    }

    public static TypeSubstitution Closing(MemberType conformer, IEnumerable<AbstractType> reached)
    {
        var slots = new List<TypeParameter>();
        var fillers = new List<IMistType?>();

        foreach(var slot in reached.SelectMany(abstractType => abstractType.TypeSlotsList).Where(slot => slot.TypeParametersList.Count == 0))
        {
            slots.Add(slot);
            fillers.Add(Filler(slot, conformer));
        }

        return TypeSubstitution.ForParameters(slots, fillers);
    }
}