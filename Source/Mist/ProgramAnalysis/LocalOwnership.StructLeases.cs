using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    private readonly HashSet<LocalVariable> live = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<LocalVariable> constructed = new(ReferenceEqualityComparer.Instance);

    public bool ReadsLive(LocalVariable local)
    {
        return live.Contains(local);
    }

    /// <summary>
    /// The tier a struct lease takes in place of its copy's cap (<see cref="StructLeases"/>): a located struct not Capped keeps
    /// what it was chosen and one that is Capped is never borrowed, so a use that changes it is refused. Any other struct is
    /// never a borrowed lease, since its local is a copy (6.6 and 7.1): one whose uses need more than a frozen copy grants, or
    /// whose lender changes under it, is an owned construction from its lender, which is why its clone is made even from an
    /// owned lender (<see cref="Constructs"/>), and which a lender a clone cannot be made from leaves at the copy's cap.
    /// </summary>
    private ThisTier StructLease(LocalVariable local, ThisTier chosen, ThisTier copy, IReadOnlyList<Expression> values, Statement? home, bool lenderChanges)
    {
        _ = constructed.Remove(local);
        if(LendingConvention.Located(Requirement.Unrefined(local.Type)))
        {
            return Uncapped(local, values, home) ? chosen : copy == ThisTier.Borrowed ? ThisTier.Frozen : copy;
        }

        copy = copy == ThisTier.Borrowed ? ThisTier.Frozen : copy;
        if(copy is > ThisTier.None and < ThisTier.Owned && (demands!.Required(local) > copy || lenderChanges) && values.All(value => Leaves(value, local).Any()
            && OwnershipAnalyzer.Selected(value).All(leaf => leaf is CloneExpression { PendingInto: var into } clone && ReferenceEquals(into, local)
                && SourceOf(clone.Source) > ThisTier.None && !CallsItself(clone)
                && (ThisTiers.IsValue(Requirement.Unrefined(local.Type)) || (clone.CopiesOwnedFields && OwnedStructCopies.Of(local.Type, OwnedSlots.Clones).Refusal is null)))))
        {
            _ = constructed.Add(local);
            return ThisTier.Owned;
        }

        return copy;
    }

    private bool Constructs(CloneExpression clone)
    {
        return clone.PendingInto is { } into && constructed.Contains(into);
    }

    private bool Uncapped(LocalVariable local, IReadOnlyList<Expression> values, Statement? home)
    {
        return !StructLeases.Capped(local, values, home, IsCaptured(local));
    }

    private bool ReadLive(LocalVariable local, Statement? home)
    {
        if(!LendingConvention.Located(Requirement.Unrefined(local.Type)) || !Uncapped(local, demands!.ValuesOf(local), home))
        {
            return false;
        }

        _ = live.Add(local);
        return true;
    }
}