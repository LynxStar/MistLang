using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class StatedShapes
{
    public static IReadOnlyList<IMethod> Resolve(
        IReadOnlyList<IMethod> candidates, int written, IStatedFacts facts, IStatedReadings readings)
    {
        var ordered = new List<IMethod>();
        foreach(var candidate in candidates)
        {
            if(IsSlotted(candidate, written, facts))
            {
                ordered.Add(candidate);
            }
        }

        if(ordered.Count == 0)
        {
            return ordered;
        }

        foreach(var candidate in candidates)
        {
            if(candidate.TypeParameters.Count == written && !facts.HasSlot(candidate, written) && facts.AbsorbingSlot(candidate) is null)
            {
                ordered.Add(candidate);
            }
        }

        for(var i = 0; i < ordered.Count; i++)
        {
            readings.Keep(ordered[i], Earlier(ordered, i, facts, readings) ?? readings.TryFor(ordered[i]));
        }

        return ordered;
    }

    private static bool IsSlotted(IMethod candidate, int written, IStatedFacts facts)
    {
        return candidate.TypeParameters.Count == written && facts.HasSlot(candidate, written);
    }

    private static IStatedReading? Earlier(
        IReadOnlyList<IMethod> ordered, int position, IStatedFacts facts, IStatedReadings readings)
    {
        for(var i = 0; i < position; i++)
        {
            if(SameShape(ordered[i].TypeParameters, ordered[position].TypeParameters, facts))
            {
                return readings.Of(ordered[i]);
            }
        }

        return null;
    }

    private static bool SameShape(IReadOnlyList<ITypeParameter> left, IReadOnlyList<ITypeParameter> right, IStatedFacts facts)
    {
        if(left.Count != right.Count)
        {
            return false;
        }

        for(var i = 0; i < left.Count; i++)
        {
            var reads = ReadsValue(left[i], facts);
            if(reads != ReadsValue(right[i], facts) || (reads && !ReferenceEquals(left[i], right[i])))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ReadsValue(ITypeParameter slot, IStatedFacts facts)
    {
        return facts.IsDependent(slot) && !facts.IsPack(slot);
    }

    public static bool NeedsShared(
        IReadOnlyList<IMethod> candidates, IReadOnlyList<IMethod> separate, IStatedFacts facts, IStatedReadings readings)
    {
        foreach(var candidate in candidates)
        {
            if(readings.Of(candidate) is null && facts.AbsorbingSlot(candidate) is not null)
            {
                return true;
            }
        }

        foreach(var candidate in separate)
        {
            if(readings.Of(candidate) is { } own && HoldsSpread(own.Arguments, facts))
            {
                return true;
            }
        }

        return false;
    }

    public static bool HoldsSpread(IReadOnlyList<IMistType> arguments, IStatedFacts facts)
    {
        foreach(var argument in arguments)
        {
            if(facts.IsSpread(argument))
            {
                return true;
            }
        }

        return false;
    }
}