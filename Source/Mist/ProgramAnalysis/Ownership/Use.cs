using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// One action on one place. <see cref="Until"/> names what ends the grant a lending action makes: a lease
/// name or a task. Null means the call that makes it, so the grant is gone once the step is judged.
/// </summary>
internal readonly record struct Use(Place Place, Holder Holder, UseAction Action, object At, object? Until = null);

internal readonly record struct StepUses(ImmutableArray<object> Ends, ImmutableArray<Use> Uses)
{
    public static StepUses None => new([], []);
}

internal readonly record struct Grant(Place Lender, Holder Tier, object Until, object At);

internal readonly record struct Refusal(Use Use, Holder? Holder = null, Place? Moved = null, Grant? Lent = null);