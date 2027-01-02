using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class StatedCandidates
{
    public static IReadOnlyList<IMethod> Taking(
        IReadOnlyList<IMethod> candidates, IStatedReading? shared, IStatedFacts facts, IStatedReadings readings)
    {
        var kept = new List<IMethod>();
        var refusing = new List<IMethod>();
        var taken = false;
        foreach(var candidate in candidates)
        {
            if(!IsJudged(candidate, shared, facts, readings))
            {
                AddOnce(kept, candidate);
            }
            else if(Takes(candidate, shared, facts, readings))
            {
                AddOnce(kept, candidate);
                taken = true;
            }
            else
            {
                refusing.Add(candidate);
            }
        }

        if(!taken || refusing.Count == 0)
        {
            return candidates;
        }

        foreach(var candidate in refusing)
        {
            readings.Forget(candidate);
        }

        return kept;
    }

    private static void AddOnce(List<IMethod> kept, IMethod candidate)
    {
        foreach(var earlier in kept)
        {
            if(ReferenceEquals(earlier, candidate))
            {
                return;
            }
        }

        kept.Add(candidate);
    }

    private static bool IsJudged(IMethod candidate, IStatedReading? shared, IStatedFacts facts, IStatedReadings readings)
    {
        var absorbs = facts.AbsorbingSlot(candidate) is not null;
        if(readings.Of(candidate) is null)
        {
            return shared is not null && absorbs;
        }

        return !absorbs;
    }

    private static bool Takes(IMethod candidate, IStatedReading? shared, IStatedFacts facts, IStatedReadings readings)
    {
        if(readings.Of(candidate) is { } own)
        {
            return MatchesKinds(candidate.TypeParameters, own.Arguments, facts);
        }

        if(shared is { } read)
        {
            foreach(var argument in read.Arguments)
            {
                if(facts.IsFailed(argument))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool MatchesKinds(IReadOnlyList<ITypeParameter> slots, IReadOnlyList<IMistType> arguments, IStatedFacts facts)
    {
        for(var i = 0; i < Math.Min(slots.Count, arguments.Count); i++)
        {
            if(facts.IsFailed(arguments[i]) || facts.IsDependent(slots[i]) != facts.IsValue(arguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static int? RefusedSpread(IReadOnlyList<IMethod> candidates, IReadOnlyList<IMistType> arguments, IStatedFacts facts)
    {
        IMethod? first = null;
        foreach(var candidate in candidates)
        {
            if(TakesCount(candidate, arguments.Count, facts))
            {
                if(UnacceptedSpread(candidate, arguments, facts) is null)
                {
                    return null;
                }

                first ??= candidate;
            }
        }

        if(first is { } rejected)
        {
            return UnacceptedSpread(rejected, arguments, facts);
        }

        return null;
    }

    public static IReadOnlyList<IMethod> AcceptingSpreads(
        IReadOnlyList<IMethod> candidates, IReadOnlyList<IMistType> arguments, IStatedFacts facts)
    {
        if(!StatedShapes.HoldsSpread(arguments, facts))
        {
            return candidates;
        }

        var accepting = new List<IMethod>();
        foreach(var candidate in candidates)
        {
            if(TakesCount(candidate, arguments.Count, facts) && UnacceptedSpread(candidate, arguments, facts) is null)
            {
                accepting.Add(candidate);
            }
        }

        if(accepting.Count == 0)
        {
            return candidates;
        }

        return accepting;
    }

    private static bool TakesCount(IMethod candidate, int written, IStatedFacts facts)
    {
        var count = candidate.TypeParameters.Count;
        return count == written || (count - 1 <= written && facts.AbsorbingSlot(candidate) is not null);
    }

    private static int? UnacceptedSpread(IMethod candidate, IReadOnlyList<IMistType> arguments, IStatedFacts facts)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(facts.IsSpread(arguments[i]) && !facts.AcceptsSpread(candidate, arguments.Count, i))
            {
                return i;
            }
        }

        return null;
    }

    public static IReadOnlyList<IMethod> Widening(IReadOnlyList<IMethod> lessSpecific, int written, IStatedFacts facts)
    {
        var eligible = new List<IMethod>();
        foreach(var candidate in lessSpecific)
        {
            if(facts.AbsorbingSlot(candidate) is null && !facts.HasSlot(candidate, written))
            {
                eligible.Add(candidate);
            }
        }

        return eligible;
    }
}