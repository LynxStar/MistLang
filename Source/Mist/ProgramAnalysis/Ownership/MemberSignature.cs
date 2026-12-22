using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What a member proved from its own body, as a caller sees it. It holds no body and no node of one, so a row
/// that judges a call cannot read what it calls (ownership-v3 Requirement 21.5). The Tiers of the parameters
/// and the result are on the declaration. <see cref="Needs"/> is filled for a lambda, a local function and an
/// async block only: what its body uses of each enclosing binding and of <c>this</c>. <see cref="Readonly"/>
/// is the readonly promise the member keeps, written or inferred. Two signatures are equal when they say the
/// same, whatever arrays hold it, since the pass that builds them stops when none changed. A read's
/// <see cref="ContextRead.Through"/> is what a report names for it (Requirement 20.9) and no part of that
/// equality: the member itself where its own clause declares the read, otherwise the first member in source
/// order whose call in the body makes it, or the async block whose creation does.
/// </summary>
internal sealed record MemberSignature(ThisTier Level, ImmutableArray<ContextRead> Reads, bool ReturnsFresh, ImmutableArray<Need> Needs)
{
    public static MemberSignature Nothing { get; } = new(ThisTier.None, [], false, []);

    public bool Readonly { get; init; }

    public bool Equals(MemberSignature? other)
    {
        return other is not null
            && Level == other.Level
            && ReturnsFresh == other.ReturnsFresh
            && Readonly == other.Readonly
            && Reads.Length == other.Reads.Length
            && Reads.All(other.Reads.Contains)
            && Needs.Length == other.Needs.Length
            && Needs.All(other.Needs.Contains);
    }

    // Freshness is left out because no check reads it but UsesTable.ReturnFreshness, which the pass asks again on its own.
    // Through is in, though equality ignores it: a caller's findings name it. Order is in, since findings follow it.
    public bool ChecksAs(MemberSignature other)
    {
        return ReferenceEquals(this, other)
            || (Level == other.Level
                && Readonly == other.Readonly
                && Reads.AsSpan().SequenceEqual(other.Reads.AsSpan())
                && Reads.Zip(other.Reads).All(read => ReferenceEquals(read.First.Through, read.Second.Through))
                && Needs.AsSpan().SequenceEqual(other.Needs.AsSpan()));
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Level, ReturnsFresh, Readonly, Reads.Length, Needs.Length);
    }
}

internal readonly record struct ContextRead(IMistType Type, Holder Tier, object? Through = null)
{
    public bool Equals(ContextRead other)
    {
        return EqualityComparer<IMistType>.Default.Equals(Type, other.Type) && Tier == other.Tier;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Type, Tier);
    }
}

internal readonly record struct Need(object Of, Holder Tier, bool AsLeaseArgument);