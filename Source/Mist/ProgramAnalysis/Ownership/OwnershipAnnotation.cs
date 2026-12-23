using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// All the lifetime plan and the emitter read of one body's check. <see cref="Tiers"/> holds only locals that
/// write no Tier, and <see cref="Clones"/> says whether each position the binder marked calls <c>Clone()</c>.
/// </summary>
internal sealed record OwnershipAnnotation(ImmutableDictionary<LocalVariable, Holder> Tiers, ImmutableDictionary<CloneExpression, bool> Clones)
{
    public ImmutableDictionary<SwitchExpression, Expression> SwitchFieldOwners { get; init; } = ImmutableDictionary<SwitchExpression, Expression>.Empty;
}