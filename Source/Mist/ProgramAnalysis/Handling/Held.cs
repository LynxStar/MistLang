using System.Collections.Immutable;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal readonly record struct Held(object Source, TypeParameter? OnlyIf = null)
{
    public static readonly object This = new();

    public static ImmutableHashSet<Held> Nothing { get; } = [];
}

internal enum HandlingKind
{
    Changed,
    Kept,
    PassedOn,
    Formatted,
}

internal readonly record struct Misuse(object Source, HandlingKind Kind, TypeParameter? OnlyIf);

/// <summary>
/// What a caller has to know of a member to follow a readonly value through a call of it (readonly-contexts Requirement 22),
/// proved from the member's own body and the signatures of what it calls. <see cref="Misuses"/> is each thing it does with a
/// parameter, or with its instance, that a readonly parameter would refuse, <see cref="Results"/> is what its result may
/// come from, and <see cref="Stored"/> is what it may leave in its own instance: harmless where the caller follows that
/// instance, and a misuse everywhere else. A parameter written readonly has only the second, since the member's own body is
/// refused for the first. A source is the declaration's own <see cref="Parameter"/>, a setter's value, or
/// <see cref="Held.This"/>, and for a local function also a variable of the body around it. OnlyIf is the type parameter whose
/// argument decides whether anything can change the value, and null where something can whatever the argument is.
/// </summary>
internal sealed record HandlingSignature(ImmutableHashSet<Misuse> Misuses, ImmutableHashSet<Held> Results, ImmutableHashSet<Held> Stored)
{
    public static HandlingSignature Nothing { get; } = new([], [], []);

    public IEnumerable<Misuse> MisusesOf(object source, bool isInstanceFollowed)
    {
        var misuses = source is Parameter { Modifier.IsReadonly: true } ? [] : Misuses.Where(misuse => ReferenceEquals(misuse.Source, source));

        return isInstanceFollowed ? misuses
            : misuses.Union(Stored.Where(held => ReferenceEquals(held.Source, source)).Select(held => new Misuse(source, HandlingKind.Kept, held.OnlyIf)));
    }

    public bool Same(HandlingSignature other)
    {
        return Misuses.SetEquals(other.Misuses) && Results.SetEquals(other.Results) && Stored.SetEquals(other.Stored);
    }
}