using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What a member proved from its own body, as a caller sees it. It holds no body and no node of one, so a row
/// that judges a call cannot read what it calls (ownership-v3 Requirement 21.5). The Tiers of the parameters
/// and the result are on the declaration. <see cref="Needs"/> is filled for a lambda, a local function and an
/// async block only: what its body uses of each enclosing binding and of <c>this</c>.
/// </summary>
internal sealed record MemberSignature(ThisTier Level, ImmutableArray<ContextRead> Reads, bool ReturnsFresh, ImmutableArray<Need> Needs)
{
    public static MemberSignature Nothing { get; } = new(ThisTier.None, [], false, []);
}

internal readonly record struct ContextRead(IMistType Type, Holder Tier);

internal readonly record struct Need(object Of, Holder Tier, bool AsLeaseArgument);