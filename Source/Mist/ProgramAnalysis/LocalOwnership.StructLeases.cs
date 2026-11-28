using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    private readonly HashSet<LocalVariable> live = new(ReferenceEqualityComparer.Instance);

    public bool ReadsLive(LocalVariable local)
    {
        return live.Contains(local);
    }

    /// <summary>
    /// The tier a struct lease takes in place of its copy's cap (<see cref="StructLeases"/>): a located struct not Capped keeps
    /// what it was chosen and one that is Capped is never borrowed, so a use that changes it is refused; any other struct whose
    /// uses need more than its copy grants becomes an owned clone of its lender wherever that clone is made.
    /// </summary>
    private ThisTier StructLease(LocalVariable local, ThisTier chosen, ThisTier copy, IReadOnlyList<Expression> values, Statement? home)
    {
        if(LendingConvention.Located(Requirement.Unrefined(local.Type)))
        {
            return Uncapped(local, values, home) ? chosen : copy == ThisTier.Borrowed ? ThisTier.Frozen : copy;
        }

        return copy is > ThisTier.None and < ThisTier.Owned && demands!.Required(local) > copy && values.All(value => Leaves(value, local).Any()
            && OwnershipAnalyzer.Selected(value).All(leaf => leaf is CloneExpression { PendingInto: var into } clone && ReferenceEquals(into, local)
                && SourceOf(clone.Source) is > ThisTier.None and < ThisTier.Owned))
            ? ThisTier.Owned
            : copy;
    }

    private bool Uncapped(LocalVariable local, IReadOnlyList<Expression> values, Statement? home)
    {
        return !StructLeases.Capped(local, values, home, IsCaptured(local));
    }

    private bool ReadLive(LocalVariable local, Statement? home)
    {
        if(!Uncapped(local, demands!.ValuesOf(local), home))
        {
            return false;
        }

        _ = live.Add(local);
        return true;
    }
}