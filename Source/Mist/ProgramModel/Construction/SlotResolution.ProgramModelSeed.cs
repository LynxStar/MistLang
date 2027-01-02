using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal interface ISlotAbstracts
{
    void Start(IReadOnlyList<IMistType> roots);

    bool MoveNext();

    IAbstractType Definition { get; }

    IMistType Closing { get; }
}

internal interface ISlotEntities
{
    ITypeSlot Declared(ITypeSlot slot);

    IMistType? Optional(ITypeSlot slot);

    IMistType? CloneSource(IConcreteType subject);

    IMistType Apply(IMistType receiver, IMistType written);

    IMistType Expand(IMistType receiver, ITypeAlias alias, IReadOnlyList<IMistType> arguments, IMistType written);

    IMistType Construct(IMemberType nested, IReadOnlyList<IMistType> arguments, IMistType receiver);

    IMistType Substitute(ITypeSlot slot, IReadOnlyList<IMistType> arguments, IMistType written);

    IMistType Replace(ITypeSlot slot, IMistType present, IMistType written);

    IMistType Reference(ITypeParameter receiver, ITypeSlot slot, IMistType closing, IReadOnlyList<IMistType> arguments);
}

internal interface ISlotBindings
{
    void Add(ITypeSlot slot, IMistType? filler);
}

internal sealed class SlotWalk
{
    private readonly ISlotAbstracts abstracts;

    private IReadOnlyList<ITypeSlot>? slots;

    private int index;

    public SlotWalk(ITypeParameter receiver, ISlotAbstracts abstracts)
    {
        this.abstracts = abstracts;
        var roots = new List<IMistType>();
        foreach(var constraint in receiver.Constraints)
        {
            if(constraint is ITypeConstraint typed)
            {
                roots.Add(typed.ConstraintType);
            }
        }

        abstracts.Start(roots);
    }

    public IMistType Closing()
    {
        return abstracts.Closing;
    }

    public ITypeSlot? Next()
    {
        while(true)
        {
            if(slots is IReadOnlyList<ITypeSlot> available && index < available.Count)
            {
                var slot = available[index];
                index++;
                return slot;
            }

            if(!abstracts.MoveNext())
            {
                return null;
            }

            slots = abstracts.Definition.TypeSlots;
            index = 0;
        }
    }
}

internal sealed class SlotLookup
{
    private readonly string name;

    private readonly int arity;

    public bool FoundName { get; private set; }

    public ITypeSlot? Match { get; private set; }

    public IMistType? Closing { get; private set; }

    public SlotLookup(string name, int arity)
    {
        this.name = name;
        this.arity = arity;
    }

    public bool Find(SlotWalk walk)
    {
        while(walk.Next() is ITypeSlot slot)
        {
            if(TypeSpelling.StripArity(slot.Name) == name)
            {
                FoundName = true;
                if(slot.TypeParameters.Count == arity)
                {
                    Match = slot;
                    Closing = walk.Closing();
                    return true;
                }
            }
        }

        return false;
    }
}

internal static class SlotResolution
{
    public static IMistType? RootAt(IMemberType subject, IReadOnlyList<IConformanceDeclaration> conformances, int index)
    {
        var bases = subject.BaseAbstractTypes;
        if(index < bases.Count)
        {
            return bases[index];
        }

        var offset = index - bases.Count;
        if(offset < conformances.Count)
        {
            return conformances[offset].AbstractType;
        }

        return null;
    }

    public static IMistType? Project(ITypeSlot slot, IMistType receiver, IReadOnlyList<IMistType> arguments,
        ISlotAbstracts abstracts, ISlotEntities entities)
    {
        if(receiver is ITypeParameter parameter)
        {
            var declared = entities.Declared(slot);
            var walk = new SlotWalk(parameter, abstracts);
            while(walk.Next() is ITypeSlot candidate)
            {
                if(ReferenceEquals(candidate, declared))
                {
                    return entities.Reference(parameter, slot, walk.Closing(), arguments);
                }
            }

            return null;
        }

        return Resolve(slot, receiver, arguments, entities);
    }

    public static IMistType? Resolve(ITypeSlot slot, IMistType receiver, IReadOnlyList<IMistType>? arguments, ISlotEntities entities)
    {
        if(entities.Optional(slot) is IMistType optional)
        {
            var declared = entities.Declared(slot);
            if(Resolve(declared, receiver, arguments, entities) is IMistType present)
            {
                return entities.Replace(declared, present, optional);
            }

            return null;
        }

        var bases = new HashSet<IConcreteType>();
        var current = receiver;
        while(Definition(current) is IConcreteType concrete && bases.Add(concrete))
        {
            if(DeclaredFiller(slot, concrete) is IMistType direct)
            {
                return Fill(slot, current, direct, arguments, entities);
            }

            if(entities.CloneSource(concrete) is IMistType source)
            {
                var sources = new HashSet<IConcreteType>();
                _ = sources.Add(concrete);
                var named = entities.Apply(current, source);
                while(Definition(named) is IConcreteType owner && sources.Add(owner))
                {
                    if(DeclaredFiller(slot, owner) is IMistType filler)
                    {
                        return Fill(slot, named, filler, arguments, entities);
                    }

                    if(entities.CloneSource(owner) is IMistType next)
                    {
                        named = entities.Apply(named, next);
                    }
                    else
                    {
                        break;
                    }
                }
            }

            if(concrete.BaseType is IMistType inherited)
            {
                current = entities.Apply(current, inherited);
            }
            else
            {
                break;
            }
        }

        return null;
    }

    public static IMistType? DeclaredFiller(ITypeSlot slot, IMemberType conformer)
    {
        var name = TypeSpelling.StripArity(slot.Name);
        foreach(var nested in conformer.NestedTypes)
        {
            if(nested is IMemberType member && TypeSpelling.StripArity(member.Name) == name
                && member.TypeParameters.Count == slot.TypeParameters.Count)
            {
                return member;
            }

            if(nested is ITypeAlias alias && alias.AliasedType is not null
                && alias.TypeParameters.Count == slot.TypeParameters.Count && TypeSpelling.StripArity(alias.Name) == name)
            {
                return alias;
            }
        }

        return null;
    }

    private static IMistType Fill(ITypeSlot slot, IMistType receiver, IMistType filler,
        IReadOnlyList<IMistType>? arguments, ISlotEntities entities)
    {
        if(arguments is null && slot.TypeParameters.Count > 0)
        {
            return filler;
        }

        if(filler is ITypeAlias alias && alias.AliasedType is IMistType target)
        {
            if(arguments is IReadOnlyList<IMistType> supplied)
            {
                return entities.Expand(receiver, alias, supplied, target);
            }

            return entities.Apply(receiver, target);
        }

        if(filler is IMemberType nested && arguments is IReadOnlyList<IMistType> actual && actual.Count > 0)
        {
            return entities.Construct(nested, actual, receiver);
        }

        return entities.Apply(receiver, filler);
    }

    private static IMistType Definition(IMistType subject)
    {
        if(subject is IConstructedType applied)
        {
            return applied.Definition;
        }

        return subject;
    }

    public static bool IsApplied(IMistType subject)
    {
        return subject is IConstructedType applied && applied.Definition is ITypeSlot;
    }

    public static ITypeConstraint? BoundConstraint(ITypeSlot slot)
    {
        foreach(var constraint in slot.Constraints)
        {
            if(constraint is ITypeConstraint bound && Definition(bound.ConstraintType) is IAbstractType)
            {
                return bound;
            }
        }

        return null;
    }

    public static IMistType? Bound(IMistType subject, ISlotEntities entities)
    {
        if(subject is IConstructedType applied && applied.Definition is ITypeSlot slot
            && slot.TypeParameters.Count > 0 && BoundConstraint(slot) is ITypeConstraint bound)
        {
            return entities.Substitute(slot, applied.TypeArguments, bound.ConstraintType);
        }

        return null;
    }

    public static void Collect(IMemberType conformer, IAbstractType definition, ISlotEntities entities, ISlotBindings bindings)
    {
        foreach(var slot in definition.TypeSlots)
        {
            if(slot.TypeParameters.Count == 0)
            {
                bindings.Add(slot, Resolve(slot, conformer, null, entities));
            }
        }
    }
}