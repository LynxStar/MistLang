using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal readonly record struct Held(object Source, TypeParameter? OnlyIf = null)
{
    public static readonly InstancePart This = new("");

    public static readonly object Anything = new();

    public static ImmutableHashSet<Held> Nothing { get; } = [];
}

/// <summary>
/// The member's own instance as a source: what its field or automatic property of this name reaches, or all of it where
/// <see cref="Place"/> is empty.
/// </summary>
internal sealed record InstancePart(string Place, bool IsSure = false);

/// <summary>
/// What is ambient for a type where the member runs, and so what its caller offers: the member has no clause that names it
/// and writes no block around the call that reads it. <see cref="Function"/> is the local function whose caller offers it.
/// </summary>
internal sealed record AmbientValue(IMistType Key, Method? Function)
{
    public bool Equals(AmbientValue? other)
    {
        return other is not null && ReferenceEquals(Function, other.Function) && ContextKeys.Same(Key, other.Key);
    }

    public override int GetHashCode()
    {
        return Function is null ? 0 : RuntimeHelpers.GetHashCode(Function);
    }
}

internal readonly record struct Placed(string Place, Held Held);

internal enum HandlingKind
{
    Changed,
    Kept,
    PassedOn,
    Formatted,
}

internal readonly record struct Misuse(object Source, HandlingKind Kind, TypeParameter? OnlyIf);

/// <summary>
/// What a caller has to know of a member to follow a readonly value through a call of it (readonly-contexts Requirement 22).
/// <see cref="Misuses"/> is each thing it does with a parameter, or with its instance, that a readonly parameter would
/// refuse, <see cref="Results"/> is what its result may come from, and <see cref="Stored"/> is what it may leave in each
/// field of its own instance, from another field of it included: harmless where the caller follows that instance, and a
/// misuse everywhere else. That is the only misuse of a parameter written readonly, since the member's own body is refused
/// for any other. <see cref="Unseen"/> is what it lets code reach that none of these describe, <see cref="Held.Anything"/>
/// where that cannot be told. A source is the declaration's own <see cref="Parameter"/>, a setter's value, or an
/// <see cref="InstancePart"/>, a clause's <see cref="ContextBinding"/> or an <see cref="AmbientValue"/>, and for a local
/// function also a variable of the body around it. OnlyIf is the type parameter
/// whose argument decides whether anything can change the value, and null where something can whatever the argument is.
/// </summary>
internal sealed record HandlingSignature(ImmutableHashSet<Misuse> Misuses, ImmutableHashSet<Held> Results, ImmutableHashSet<Placed> Stored, ImmutableHashSet<Held> Unseen)
{
    public HandlingEffects? Effects { get; init; }

    public ImmutableDictionary<object, HandlingEffects> InCycle { get; init; } = ImmutableDictionary<object, HandlingEffects>.Empty;

    public static HandlingSignature Nothing { get; } = new([], [], [], []) { Ambient = ImmutableArray<object>.Empty };

    public IReadOnlyList<object> Ambient
    {
        get => field ??= Misuses.Select(misuse => misuse.Source).Concat(Results.Select(held => held.Source))
            .Concat(Stored.Select(placed => placed.Held.Source)).Where(source => source is ContextBinding or AmbientValue).Distinct().ToImmutableArray();
        private init;
    }

    public IEnumerable<Misuse> MisusesOf(object source, bool isInstanceFollowed)
    {
        var misuses = source is Parameter { Modifier.IsReadonly: true } ? [] : Misuses.Where(misuse => Equals(misuse.Source, source));

        return isInstanceFollowed ? misuses
            : misuses.Union(Stored.Where(placed => Equals(placed.Held.Source, source)).Select(placed => new Misuse(source, HandlingKind.Kept, placed.Held.OnlyIf)));
    }

    public bool Same(HandlingSignature other)
    {
        return Misuses.SetEquals(other.Misuses) && Results.SetEquals(other.Results) && Stored.SetEquals(other.Stored) && Unseen.SetEquals(other.Unseen)
            && (Effects is null ? other.Effects is null : other.Effects is not null && Effects.Same(other.Effects))
            && InCycle.Count == other.InCycle.Count && InCycle.All(pair => other.InCycle.TryGetValue(pair.Key, out var effects) && pair.Value.Same(effects));
    }
}