using Mist.Common.Diagnostics;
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
    private int lowest = int.MaxValue;

    public ThisTier Required(Method method)
    {
        return method.DeclaredThisTier ?? (SlotFillers.IsSlot(method) ? Neediest(method)?.Tier ?? ThisTier.None : Inferred(method));
    }

    /// <summary>
    /// A call through an abstract slot runs whichever filler the type argument brings, so it needs the most <c>this</c>
    /// access any filler in the program needs. A filler that consumes <c>this</c> is refused at its conformance
    /// (<see cref="ProgramAnalysisDiagnostics.CloneSlotConsumesReceiver"/>), so it adds nothing here.
    /// </summary>
    public (Method Filler, ConcreteType Type, ThisTier Tier)? Neediest(Method slot)
    {
        return SlotFillers.Of(slot, OwnedSlots.Clones).Where(each => !open.ContainsKey(each.Filler))
            .Select(each => (each.Filler, each.Type, Tier: Required(each.Filler))).Where(each => each.Tier is not (ThisTier.Owned or ThisTier.None))
            .OrderByDescending(each => each.Tier).Select(each => ((Method, ConcreteType, ThisTier)?)each).FirstOrDefault();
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