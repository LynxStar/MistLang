using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    private readonly Dictionary<Method, ThisTier> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, (int Depth, ThisTier Tier)> open = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, (ThisTier Tier, int Lowest)> tentative = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, IReadOnlyList<Method>> fillers = new(ReferenceEqualityComparer.Instance);
    private int lowest = int.MaxValue;

    public ThisTier Required(Method method)
    {
        var own = method.DeclaredThisTier ?? (CloneCalls.IsSlot(method) ? ThroughSlot() : Inferred(method));
        return CloneCalls.IsSlot(method) ? own : Max(own, ThroughAbstract(method));
    }

    /// <summary>
    /// A call of an abstract type's member runs whichever owned type's filler the receiver brings, so, as for
    /// <see cref="ThroughSlot"/>, it needs the most <c>this</c> access any of those fillers needs.
    /// </summary>
    private ThisTier ThroughAbstract(Method slot)
    {
        var declaration = slot.SourceDeclaration ?? slot;
        if(declaration is not { DeclaringType: AbstractType declaring, Modifiers.IsStatic: false } || ForeignMembers.Is(declaration))
        {
            return ThisTier.None;
        }

        if(!fillers.TryGetValue(declaration, out var found))
        {
            found = [.. OwnedSlots.Clones.Concretes.Where(type => OwnedTypes.IsOwnedType(type, OwnedSlots.Clones) && Reaches(type, declaring, new HashSet<MistType>(ReferenceEqualityComparer.Instance)))
                .SelectMany(Lineage).Distinct().SelectMany(type => type.MethodsList)
                .Where(method => method is { Modifiers.IsStatic: false, Body: not null } && method.Name == declaration.Name && method.ParametersList.Count == declaration.ParametersList.Count)];
            fillers[declaration] = found;
        }

        return found.Select(Required).DefaultIfEmpty(ThisTier.None).Max();
    }

    private static IEnumerable<ConcreteType> Lineage(ConcreteType type)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        for(var current = type; current is not null && seen.Add(current); current = Definition(current.BaseType) as ConcreteType)
        {
            yield return current;
        }
    }

    private static bool Reaches(MistType? type, AbstractType target, HashSet<MistType> seen)
    {
        if(type is null || !seen.Add(type))
        {
            return false;
        }

        return ReferenceEquals(type, target)
            || (type is MemberType member && member.BaseAbstractTypes.Exists(reached => Reaches(Definition(reached), target, seen)))
            || (type is ConcreteType concrete && (concrete.ConformancesList.Exists(conformance => Reaches(Definition(conformance.AbstractType), target, seen))
                || Reaches(Definition(concrete.BaseType), target, seen)));
    }

    private static MistType? Definition(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as MistType;
    }

    /// <summary>
    /// A <c>Clone()</c> through the <c>IClonable</c> slot runs whichever filler the type argument brings, so it needs the
    /// most <c>this</c> access any filler in the program needs.
    /// </summary>
    private ThisTier ThroughSlot()
    {
        return OwnedSlots.Clones.ClonableFillers.Where(filler => filler.DeclaredThisTier != ThisTier.Owned && !open.ContainsKey(filler)).Select(Required).DefaultIfEmpty(ThisTier.None).Max();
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