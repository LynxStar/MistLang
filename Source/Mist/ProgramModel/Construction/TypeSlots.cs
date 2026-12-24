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
                if(ReferenceEquals(slot, type.Slot.Declared))
                {
                    return Reference(parameter, type.Slot, closing, arguments, interner);
                }
            }

            return null;
        }

        return Close(type.Slot, receiver, arguments, interner);
    }

    public static IMistType? Close(TypeSlot slot, IMistType receiver, IReadOnlyList<IMistType> arguments, TypeInterner? interner)
    {
        if(slot.Optional is { } optional)
        {
            return Close(slot.Declared, receiver, arguments, interner) is { } present ? Optional(slot, optional, present, interner) : null;
        }

        foreach(var (concrete, constructed, substitution) in Chain(receiver, interner))
        {
            if(DeclaredFiller(slot, concrete) is { } filler)
            {
                return filler switch
                {
                    TypeAlias { AliasedType: { } aliased } alias => substitution
                        .Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, arguments)).Apply(aliased, interner),
                    MemberType nested when arguments.Count > 0 => TypeSubstitution.Construct(nested, arguments, constructed, interner),
                    _ => substitution.Apply(filler, interner),
                };
            }
        }

        return null;
    }

    public static IMistType? Filler(TypeSlot slot, MemberType conformer)
    {
        if(slot.Optional is { } optional)
        {
            return Filler(slot.Declared, conformer) is { } present ? Optional(slot, optional, present, interner: null) : null;
        }

        foreach(var (concrete, _, substitution) in Chain(conformer, interner: null))
        {
            if(DeclaredFiller(slot, concrete) is { } filler)
            {
                return filler switch
                {
                    _ when slot.TypeParametersList.Count > 0 => filler,
                    TypeAlias { AliasedType: { } aliased } => substitution.Apply(aliased, interner: null),
                    _ => substitution.Apply(filler, interner: null),
                };
            }
        }

        return null;
    }

    private static IMistType Optional(TypeSlot slot, UnionType optional, IMistType present, TypeInterner? interner)
    {
        return TypeSubstitution.ForParameters([slot.Declared], [present]).Apply(optional, interner);
    }

    private static IEnumerable<(ConcreteType Type, ConstructedType? Constructed, TypeSubstitution Substitution)> Chain(IMistType receiver, TypeInterner? interner)
    {
        var seen = new HashSet<ConcreteType>();
        for(var current = receiver;
            current is not null && ((current as ConstructedType)?.Definition ?? current) is ConcreteType concrete && seen.Add(concrete);)
        {
            var constructed = current as ConstructedType;
            var substitution = TypeSubstitution.ForReceiver(constructed);
            yield return (concrete, constructed, substitution);

            foreach(var source in CloneSources(concrete, substitution, interner))
            {
                yield return source;
            }

            current = concrete.BaseType is { } inherited ? substitution.Apply(inherited, interner) : null;
        }
    }

    /// <summary>
    /// A newtype declares no nested type: it names those of its source (newtypes spec Requirement 3.5), closed as the newtype names it.
    /// </summary>
    private static IEnumerable<(ConcreteType Type, ConstructedType? Constructed, TypeSubstitution Substitution)> CloneSources(
        ConcreteType clone, TypeSubstitution substitution, TypeInterner? interner)
    {
        var seen = new HashSet<ConcreteType> { clone };
        while(clone.CloneSourceType is { } named)
        {
            var source = substitution.Apply(named, interner);
            var constructed = source as ConstructedType;
            if((constructed?.Definition ?? source) is not ConcreteType declared || !seen.Add(declared))
            {
                yield break;
            }

            substitution = TypeSubstitution.ForReceiver(constructed);
            yield return (declared, constructed, substitution);
            clone = declared;
        }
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
    public static IMistType Applied(IMistType type, IMistType closing, IMistType conformer)
    {
        var definition = (MemberType)((conformer as ConstructedType)?.Definition ?? conformer);
        var self = new TypeParameter("Self", 0, definition.Scope, definition);
        self.ConstraintsList.Add(new TypeConstraint(closing));
        var projected = TypeSubstitution.Empty.WithAssociatedTypes(self, interner: null).Apply(type, interner: null);
        return TypeSubstitution.ForParameters([self], [conformer]).Apply(projected, interner: null);
    }

    public static bool IsApplied(IMistType type)
    {
        return type is ConstructedType { Definition: TypeSlot };
    }

    public static TypeConstraint? BoundConstraint(TypeSlot slot)
    {
        return slot.ConstraintsList.OfType<TypeConstraint>()
            .FirstOrDefault(constraint => ((constraint.ConstraintType as ConstructedType)?.Definition ?? constraint.ConstraintType) is AbstractType);
    }

    public static IMistType? Bound(IMistType type, TypeInterner? interner = null)
    {
        return type is ConstructedType { Definition: TypeSlot { TypeParametersList: { Count: > 0 } parameters } slot } applied && BoundConstraint(slot) is { } bound
            ? TypeSubstitution.ForParameters(parameters, applied.TypeArguments).Apply(bound.ConstraintType, interner)
            : null;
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