using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What the check publishes for one body, and all the lifetime plan and the emitter read of it: the Tier
/// inferred for each local that writes none, and for each position the binder marked whether a
/// <c>Clone()</c> is called there.
/// </summary>
internal sealed record OwnershipAnnotation(ImmutableDictionary<LocalVariable, Holder> Tiers, ImmutableDictionary<CloneExpression, bool> Clones)
{
    public ImmutableDictionary<SwitchExpression, Expression> SwitchFieldOwners { get; init; } = ImmutableDictionary<SwitchExpression, Expression>.Empty;
}