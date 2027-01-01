using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Handling;

internal sealed record FieldChanges(ImmutableDictionary<InstancePart, ImmutableHashSet<Held>> Replacements, bool IsUnsure)
{
    public bool Same(FieldChanges other)
    {
        return IsUnsure == other.IsUnsure && Replacements.Count == other.Replacements.Count
            && Replacements.All(pair => other.Replacements.TryGetValue(pair.Key, out var sources) && pair.Value.SetEquals(sources));
    }
}

internal sealed record EffectSnapshot(FieldChanges Moves, bool HandsOn, bool MayRunOthers)
{
    public bool Same(EffectSnapshot other)
    {
        return HandsOn == other.HandsOn && MayRunOthers == other.MayRunOthers && Moves.Same(other.Moves);
    }
}

internal static class CallbackContext
{
    public static bool Same(ImmutableArray<IMistType> left, ImmutableArray<IMistType> right)
    {
        return left.Length == right.Length && left.Zip(right).All(pair => ContextKeys.Same(pair.First, pair.Second));
    }
}

internal sealed record ParameterRun(Parameter Parameter, ImmutableArray<IMistType> Under, EffectSnapshot Before)
{
    public bool Same(ParameterRun other)
    {
        return ReferenceEquals(Parameter, other.Parameter) && CallbackContext.Same(Under, other.Under) && Before.Same(other.Before);
    }
}

internal sealed record StoredRun(string Place, ImmutableArray<ImmutableArray<IMistType>> Contexts, EffectSnapshot Before)
{
    public bool Same(StoredRun other)
    {
        return Place == other.Place && Before.Same(other.Before) && Contexts.Length == other.Contexts.Length
            && Contexts.Zip(other.Contexts).All(pair => CallbackContext.Same(pair.First, pair.Second));
    }
}

// Each run carries the cumulative replacements before it. An absent field survives, an empty set replaces it with no tracked source.
internal sealed record HandlingEffects(ImmutableArray<ParameterRun> Parameters, ImmutableArray<StoredRun> Stored,
    ImmutableArray<FieldChanges> Amid, EffectSnapshot? Exit, bool MayFinishLater, bool MayReplace)
{
    public bool Same(HandlingEffects other)
    {
        return MayFinishLater == other.MayFinishLater && MayReplace == other.MayReplace
            && (Exit is null ? other.Exit is null : other.Exit is not null && Exit.Same(other.Exit))
            && Parameters.Length == other.Parameters.Length && Parameters.Zip(other.Parameters).All(pair => pair.First.Same(pair.Second))
            && Stored.Length == other.Stored.Length && Stored.Zip(other.Stored).All(pair => pair.First.Same(pair.Second))
            && Amid.Length == other.Amid.Length && Amid.Zip(other.Amid).All(pair => pair.First.Same(pair.Second));
    }
}