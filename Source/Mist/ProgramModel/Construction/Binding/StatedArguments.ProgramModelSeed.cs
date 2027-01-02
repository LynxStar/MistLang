using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum StatedMember
{
    Keep,
    Refuse,
    Bind
}

internal sealed class StatedBinding
{
    public IReadOnlyList<IMethod> Candidates { get; }
    public IReadOnlyList<IMethod> LessSpecific { get; }
    public IReadOnlyList<IMistType>? Arguments { get; }
    public int? RefusedSpread { get; }

    public StatedBinding(
        IReadOnlyList<IMethod> candidates, IReadOnlyList<IMethod> lessSpecific, IReadOnlyList<IMistType>? arguments, int? refusedSpread)
    {
        Candidates = candidates;
        LessSpecific = lessSpecific;
        Arguments = arguments;
        RefusedSpread = refusedSpread;
    }
}

internal static class StatedArguments
{
    public static StatedMember Member(bool failed, bool isGroup)
    {
        if(failed)
        {
            return StatedMember.Keep;
        }

        if(isGroup)
        {
            return StatedMember.Bind;
        }

        return StatedMember.Refuse;
    }

    public static StatedBinding Bind(
        IReadOnlyList<IMethod> candidates, IReadOnlyList<IMethod> lessSpecific, int written, IStatedFacts facts, IStatedReadings readings)
    {
        var separate = StatedShapes.Resolve(candidates, written, facts, readings);
        var common = Common(candidates, separate, facts, readings);
        var chosen = candidates;
        if(separate.Count > 0)
        {
            chosen = StatedCandidates.Taking(candidates, common, facts, readings);
        }

        if(common is { } shared)
        {
            if(StatedCandidates.RefusedSpread(chosen, shared.Arguments, facts) is { } refused)
            {
                return new StatedBinding(chosen, [], shared.Arguments, refused);
            }

            chosen = StatedCandidates.AcceptingSpreads(chosen, shared.Arguments, facts);
        }

        var arguments = Stated(common, separate, readings);
        var packed = BindPacks(chosen, common, facts, readings);
        if(packed || separate.Count > 0)
        {
            return new StatedBinding(chosen, [], arguments, null);
        }

        return new StatedBinding(chosen, StatedCandidates.Widening(lessSpecific, written, facts), arguments, null);
    }

    private static IStatedReading? Common(
        IReadOnlyList<IMethod> candidates, IReadOnlyList<IMethod> separate, IStatedFacts facts, IStatedReadings readings)
    {
        if(separate.Count == 0)
        {
            return readings.Resolve();
        }

        if(!StatedShapes.NeedsShared(candidates, separate, facts, readings))
        {
            return null;
        }

        var shared = readings.TryShared();
        if(StatedShapes.HoldsSpread(shared.Arguments, facts))
        {
            readings.ReplayShared();
        }

        return shared;
    }

    private static IReadOnlyList<IMistType>? Stated(
        IStatedReading? common, IReadOnlyList<IMethod> separate, IStatedReadings readings)
    {
        if(common is { } shared)
        {
            return shared.Arguments;
        }

        foreach(var candidate in separate)
        {
            if(readings.Of(candidate) is { } own)
            {
                return own.Arguments;
            }
        }

        return null;
    }

    private static bool BindPacks(
        IReadOnlyList<IMethod> candidates, IStatedReading? common, IStatedFacts facts, IStatedReadings readings)
    {
        var any = false;
        foreach(var candidate in candidates)
        {
            if(facts.AbsorbingSlot(candidate) is { } absorbing && (readings.Of(candidate) ?? common) is { } reading
                && readings.Pack(candidate, absorbing, reading.Arguments) is { } bound)
            {
                readings.Keep(candidate, readings.Packed(reading, bound));
                any = true;
            }
        }

        return any;
    }
}