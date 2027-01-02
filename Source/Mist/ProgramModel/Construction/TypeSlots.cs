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
        var conformances = (type as ConcreteType)?.ConformancesList ?? [];
        for(var index = 0; SlotResolution.RootAt(type, conformances, index) is { } root; index++)
        {
            yield return root;
        }
    }

    public static IEnumerable<(TypeSlot Slot, IMistType Closing)> Through(
        TypeParameter receiver, TypeInterner? interner, Action<AbstractType>? complete = null)
    {
        using var abstracts = new SlotAbstracts(interner, complete);
        var walk = new SlotWalk(receiver, abstracts);
        while(walk.Next() is TypeSlot slot)
        {
            yield return (slot, walk.Closing());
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
        using var abstracts = new SlotAbstracts(interner);
        return SlotResolution.Project(type.Slot, receiver, arguments, abstracts, new SlotEntities(interner));
    }

    public static IMistType? Close(TypeSlot slot, IMistType receiver, IReadOnlyList<IMistType> arguments, TypeInterner? interner)
    {
        return SlotResolution.Resolve(slot, receiver, arguments, new SlotEntities(interner));
    }

    public static IMistType? Filler(TypeSlot slot, MemberType conformer)
    {
        return SlotResolution.Resolve(slot, conformer, null, SlotEntities.Uninterned);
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
        return SlotResolution.IsApplied(type);
    }

    public static TypeConstraint? BoundConstraint(TypeSlot slot)
    {
        return (TypeConstraint?)SlotResolution.BoundConstraint(slot);
    }

    public static IMistType? Bound(IMistType type, TypeInterner? interner = null)
    {
        return SlotResolution.Bound(type, new SlotEntities(interner));
    }

    public static TypeSubstitution Closing(MemberType conformer, IEnumerable<AbstractType> reached)
    {
        var bindings = new SlotBindings();
        foreach(var definition in reached)
        {
            SlotResolution.Collect(conformer, definition, SlotEntities.Uninterned, bindings);
        }

        return bindings.Build();
    }
}