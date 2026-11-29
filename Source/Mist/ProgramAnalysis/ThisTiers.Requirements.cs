using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    private readonly Dictionary<Method, ThisTier> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, (int Depth, ThisTier Tier)> open = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, (ThisTier Tier, int Lowest)> tentative = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TypeParameter, IReadOnlyList<Method>> closings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> deriving = new(ReferenceEqualityComparer.Instance);
    private int lowest = int.MaxValue;

    public ThisTier Required(Method method)
    {
        return Required(method, receiver: null);
    }

    public ThisTier Required(Method method, IMistType? receiver)
    {
        var own = method.DeclaredThisTier ?? Inferred(method);
        return SlotFillers.IsSlot(method) ? Max(own, Neediest(method, receiver)?.Tier ?? ThisTier.None) : own;
    }

    /// <summary>
    /// A call through an abstract slot runs whichever filler the type argument brings, so it needs the most <c>this</c>
    /// access any filler that can be the receiver needs; with no receiver known, any filler in the program.
    /// </summary>
    public (Method Filler, ConcreteType Type, ThisTier Tier)? Neediest(Method slot, IMistType? receiver = null)
    {
        return SlotFillers.Of(slot, OwnedSlots.Clones).Where(each => receiver is null || SlotFillers.CanBe(receiver, each.Type, OwnedSlots.Clones))
            .Select(each => (each.Filler, each.Type, Tier: Required(each.Filler))).Where(each => each.Tier != ThisTier.None)
            .OrderByDescending(each => each.Tier).Select(each => ((Method, ConcreteType, ThisTier)?)each).FirstOrDefault();
    }

    /// <summary>
    /// A derived <c>Clone</c> calls each slot's own <c>Clone</c> on the receiver's fields, as a declared one with that body
    /// does, so it needs the most <c>this</c> access any of those needs, through every level (ownership-v2 8.13): the bases'
    /// fields, the fields of every subclass whose override the receiver's runtime type may run, and, for a field of a type
    /// parameter, the <c>Clone</c> of every owned type that can close it, whether or not that type names <c>IClonable</c>.
    /// </summary>
    private ThisTier Derived(Method clone, ConcreteType type)
    {
        if(!deriving.Add(clone))
        {
            return ThisTier.None;
        }

        var needed = ThisTier.None;
        foreach(var held in Lineage(type).Concat(OwnedSlots.Clones.SubclassesOf(type)).SelectMany(current => current.FieldsList.Where(field => !field.Modifiers.IsStatic).Select(field => field.Type)
            .Concat(current.PropertiesList.Where(property => !property.Modifiers.IsStatic).Select(property => property.Type))).SelectMany(CloneDerivation.Copied))
        {
            if(Requirement.Unrefined(held) is TypeParameter parameter)
            {
                needed = Max(needed, ClosedBy(parameter));
            }
            else if(OwnedSlots.Clones.Judge(held).Kind is CloneKind.Declared or CloneKind.Derived && PurityJudge.CloneOf(held) is { } copied)
            {
                needed = Max(needed, Required(copied, held));
            }
        }

        _ = deriving.Remove(clone);
        return needed;
    }

    public (string Name, ThisTier Tier)? CloneCall(CloneExpression clone)
    {
        if(clone.CopiesOwnedFields)
        {
            return clone.IsPending ? null : ("Clone", CopyRequired(clone.Source.Type));
        }

        return PurityJudge.CloneOf(clone.Source.Type) is { } copied ? (copied.Name, Required(copied, clone.Source.Type)) : null;
    }

    /// <summary>
    /// The copy a <c>borrowed</c> lend makes of an owned struct (ownership-v3 Requirement 7.1) calls each owned slot's own
    /// <c>Clone</c> on the source's fields, as <see cref="Derived"/> reads a derived one, so it needs the most <c>this</c> access
    /// any of those needs, through nested structs, tuples and unions.
    /// </summary>
    public ThisTier CopyRequired(IMistType type)
    {
        return CopyRequired(OwnedStructCopies.Of(type, OwnedSlots.Clones));
    }

    private ThisTier CopyRequired(OwnedCopy copy)
    {
        var needed = copy.Kind == OwnedCopyKind.Clone && Requirement.Unrefined(copy.Type) is not TypeParameter
            && OwnedSlots.Clones.Judge(copy.Type).Kind is CloneKind.Declared or CloneKind.Derived && PurityJudge.CloneOf(copy.Type) is { } clone
                ? Required(clone, copy.Type)
                : ThisTier.None;
        return copy.Slots.Select(slot => slot.Copy).Concat(copy.Elements).Aggregate(needed, (tier, part) => Max(tier, CopyRequired(part)));
    }

    private ThisTier ClosedBy(TypeParameter parameter)
    {
        if(!closings.TryGetValue(parameter, out var found))
        {
            var clones = OwnedSlots.Clones;
            found = [.. clones.Concretes.Where(type => CloneDerivation.IsInMist(type) && OwnedTypes.IsOwnedType(type, clones) && SlotFillers.CanBe(parameter, type, clones))
                .Select(PurityJudge.CloneOf).OfType<Method>()];
            closings[parameter] = found;
        }

        return found.Select(Required).DefaultIfEmpty(ThisTier.None).Max();
    }

    private static IEnumerable<ConcreteType> Lineage(ConcreteType type)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        for(var current = type; current is not null && seen.Add(current); current = (current.BaseType is ConstructedType constructed ? constructed.Definition : current.BaseType) as ConcreteType)
        {
            yield return current;
        }
    }

    public ThisTier Inferred(Method method)
    {
        method = method.ClosedBlock is not null ? method.SourceDeclaration ?? method : method;
        if(inferred.TryGetValue(method, out var known))
        {
            return known;
        }

        if(open.TryGetValue(method, out var running))
        {
            lowest = Math.Min(lowest, running.Depth);
            return running.Tier;
        }

        if(tentative.TryGetValue(method, out var guess))
        {
            lowest = Math.Min(lowest, guess.Lowest);
            return guess.Tier;
        }

        if(method is { Body: null, IsDerivedClone: true, DeclaringType: ConcreteType derived })
        {
            return Derived(method, derived);
        }

        if(method.Body is null)
        {
            return ThisTier.None;
        }

        var depth = open.Count;
        var outer = lowest;
        var needed = ThisTier.None;
        int reached;
        while(true)
        {
            open[method] = (depth, needed);
            lowest = int.MaxValue;
            var found = Max(needed, Needed(method, ValueReceiver(method) ?? ExtensionReceiver(method)));
            reached = lowest;
            var settled = found == needed || reached > depth;
            needed = found;
            if(settled)
            {
                break;
            }

            tentative.Clear();
        }

        _ = open.Remove(method);
        if(reached >= depth)
        {
            inferred[method] = needed;
            foreach(var (member, (tier, _)) in tentative.Where(entry => entry.Value.Lowest >= depth).ToList())
            {
                inferred[member] = tier;
                _ = tentative.Remove(member);
            }
        }
        else
        {
            tentative[method] = (needed, reached);
        }

        lowest = Math.Min(outer, reached < depth ? reached : int.MaxValue);
        return needed;
    }
}