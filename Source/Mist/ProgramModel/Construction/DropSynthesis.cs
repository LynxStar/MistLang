using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// Which types get a <c>Drop</c> they never declared (drop-semantics Requirement 10.1). Only a type with a single
/// holder to release what it holds has one: a linear or relevant type, or an Owned_Type. The top of a class hierarchy
/// where only a subclass releases something has an empty one (<see cref="ConcreteType.DropsInSubclass"/>), so a slot
/// typed as the base still releases what it holds. No member is bound for it: ownership-v3 design point 23 has the
/// ownership check answer a synthesized <c>Drop</c> field by field. A struct is emitted flattened and inherits only a
/// declared <c>Drop</c>, which is copied into it. That copy releases the entire flattened layout.
/// </summary>
internal static class DropSynthesis
{
    public static void Run(IEnumerable<IMistType> sourceTypes)
    {
        MarkSubclassDrops([.. WithNested(sourceTypes.OfType<MistType>()).OfType<ConcreteType>().Distinct()]);
    }

    public static bool Synthesizes(CloneDerivation clones, ConcreteType type)
    {
        return Synthesizes(type, clones, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance));
    }

    private static bool Synthesizes(ConcreteType type, CloneDerivation clones, HashSet<ConcreteType> deciding)
    {
        if(Declares(type) || (type is StructType && Inherits(type, clones, deciding)))
        {
            return false;
        }

        if(!deciding.Add(type))
        {
            return false;
        }

        try
        {
            return ReleasesFields(type, clones, deciding) || (type is ClassType { IsSealed: false, DropsInSubclass: true } && !Inherits(type, clones, deciding));
        }
        finally
        {
            _ = deciding.Remove(type);
        }
    }

    public static void MarkSubclassDrops(IReadOnlyList<ConcreteType> types)
    {
        var clones = CloneDerivation.Empty;
        var deciding = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        var subclasses = new Dictionary<ConcreteType, List<ConcreteType>>(ReferenceEqualityComparer.Instance);
        foreach(var type in types.OfType<ClassType>())
        {
            if(Definition(type.BaseType) is ClassType baseType)
            {
                _ = subclasses.TryAdd(baseType, []);
                subclasses[baseType].Add(type);
            }
        }

        var ordered = types.OfType<ClassType>().Where(type => type is { IsSealed: false } && subclasses.ContainsKey(type)).OrderBy(Depth).ToList();
        for(var changed = true; changed;)
        {
            changed = false;
            foreach(var type in ordered.Where(type => !type.DropsInSubclass && !Declares(type) && !Inherits(type, clones, deciding) && Descendants(type, subclasses).Any(releases)))
            {
                type.DropsInSubclass = changed = true;
            }
        }

        bool releases(ConcreteType subclass)
        {
            return Declares(subclass) || ReleasesFields(subclass, clones, deciding);
        }
    }

    public static bool SynthesizesInChain(CloneDerivation clones, ConcreteType type)
    {
        var deciding = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        for(var current = type; current is not null && visited.Add(current); current = Definition(current.BaseType) as ConcreteType)
        {
            if(Synthesizes(current, clones, deciding))
            {
                return true;
            }
        }

        return false;
    }

    public static bool HoldsDrops(ConcreteType type)
    {
        return type.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant || OwnedDeclarations.IsOwned(type);
    }

    public static bool Droppable(CloneDerivation clones, IMistType type)
    {
        return Droppable(type, clones, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance));
    }

    private static bool Droppable(IMistType type, CloneDerivation clones, HashSet<ConcreteType> deciding)
    {
        return Releases(type, clones, deciding) || IsDisciplinedParameter(type) || TaskResult.Awaits(type);
    }

    private static bool Releases(IMistType type, CloneDerivation clones, HashSet<ConcreteType> deciding)
    {
        if(OwnedTypes.DroppableArrayElement(type, clones) is { } element)
        {
            return Droppable(element, clones, deciding);
        }

        if(ResultTransfers.Payloads(type).Any(payload => Droppable(payload, clones, deciding)))
        {
            return true;
        }

        if(UnionMembers.Union(type) is { } union)
        {
            return OptionalUnion.InnerType(union) is { } inner
                ? Releases(inner, clones, deciding)
                : union.Constituents.Any(member => Droppable(member, clones, deciding) || TaskResult.IsTask(member));
        }

        return Definition(type) is ConcreteType concrete
            && ((concrete.IsDisposableDrop && !InheritsDisposal(concrete)) || Declares(concrete) || Synthesizes(concrete, clones, deciding) || Inherits(concrete, clones, deciding));
    }

    // disposable-drop-interop Requirement 5: a `with` releases such a value, and a type that holds one in a field does not.
    public static bool InheritsDisposal(IMistType type)
    {
        return Definition(type) is ConcreteType { IsDisposableDrop: true } concrete
            && Definition(concrete.BaseType) is ConcreteType { IsDisposableDrop: true };
    }

    private static bool ReleasesFields(ConcreteType type, CloneDerivation clones, HashSet<ConcreteType> deciding)
    {
        return !Declares(type) && HoldsDrops(type) && InstanceStorage.Layout(type).SelectMany(InstanceStorage.Of).Any(slot => Droppable(slot.Type, clones, deciding));
    }

    private static int Depth(ConcreteType type)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance) { type };
        var current = Definition(type.BaseType) as ConcreteType;
        while(current is not null && visited.Add(current))
        {
            current = Definition(current.BaseType) as ConcreteType;
        }

        return visited.Count;
    }

    private static IEnumerable<ConcreteType> Descendants(ConcreteType type, Dictionary<ConcreteType, List<ConcreteType>> subclasses)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<ConcreteType>(subclasses.GetValueOrDefault(type) ?? []);

        while(pending.TryPop(out var subclass))
        {
            if(!seen.Add(subclass))
            {
                continue;
            }

            yield return subclass;

            foreach(var deeper in subclasses.GetValueOrDefault(subclass) ?? [])
            {
                pending.Push(deeper);
            }
        }
    }

    private static bool Inherits(ConcreteType type, CloneDerivation clones, HashSet<ConcreteType> deciding)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = Definition(type.BaseType) as ConcreteType; current is not null && visited.Add(current); current = Definition(current.BaseType) as ConcreteType)
        {
            if(Declares(current) || (current is not StructType && Synthesizes(current, clones, deciding)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Declares(ConcreteType type)
    {
        return !type.IsIntrinsic && type.MethodsList.Exists(method => method is { Name: "Drop", ParametersList.Count: 0 });
    }

    private static bool IsDisciplinedParameter(IMistType type)
    {
        var parameter = type as TypeParameter ?? (UnionMembers.Union(type) is { } union ? OptionalUnion.InnerType(union) : null) as TypeParameter;

        return parameter is not null && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant or TypeParameterConstraintKind.Owned,
        });
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static IEnumerable<MistType> WithNested(IEnumerable<MistType> types)
    {
        foreach(var type in types)
        {
            yield return type;

            if(type is MemberType member)
            {
                foreach(var nested in WithNested(member.NestedTypes.OfType<MistType>()))
                {
                    yield return nested;
                }
            }
        }
    }
}