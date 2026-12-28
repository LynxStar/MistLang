namespace Mist.ProgramAnalysis.Ownership;

internal readonly record struct StorageTransfer(Call Call, List<RowRefusal>? Rows)
{
    public OwnershipState? Enter(OwnershipState state)
    {
        if(Call.Storage is RestoreField restore && !state.TryReturnField(restore.Origin, restore.Alias, restore.At, out state))
        {
            Refuse(restore.At, "the assignment must return the field's own exclusive lease on every path, with no outstanding dependents");
            return null;
        }

        if(Call.Storage is RequireSlot required && !state.SlotFacts.Contains(required.Proof))
        {
            Refuse(required.At, required.Proof.Kind == SlotProofKind.Absent
                ? "the destination slot must be proven void at this call"
                : "the overwritten slot must be proven free of tracked obligations");
        }

        if(Rows is not null && !Call.Releases.IsDefaultOrEmpty)
        {
            foreach(var grant in state.Grants)
            {
                if(grant.RequiresRestore && Call.Releases.Contains(grant.Until))
                {
                    Refuse(grant.At, "the grown array must be restored to its original field on every path");
                }
            }
        }

        return state.Continuing(Call.Continues).Ending(Call.Releases);
    }

    public OwnershipState? Prepare(OwnershipState entering, out RetainedDestination? destination)
    {
        destination = null;
        if(Call.Storage is RequireLoan promised)
        {
            var proven = promised.Kind == LoanKind.Whole
                ? entering.OriginatesAt(promised.Holder, promised.Lender)
                : entering.CarriesLoan(promised.Holder, promised.Lender);
            if(!proven)
            {
                Refuse(promised.At, "the result must carry the declared parameter loan on every path");
                return null;
            }

            if(promised.Kind == LoanKind.Retained)
            {
                destination = new RetainedDestination(promised.At, lender => entering.OriginatesAt(lender, promised.Lender));
            }
        }

        if(Call.Storage is SlotChange change && !entering.TryChangeSlots(change, out entering))
        {
            Refuse(change.At, "the displaced loan must have a known lender for this array slot on every path");
            return null;
        }

        return entering;
    }

    public bool Transfer(OwnershipState state, Use use, RetainedDestination? destination, out OwnershipState after)
    {
        if(state.TryTransferRetained(use, use.Destination ?? destination, out after))
        {
            return true;
        }

        Refuse(use.At, "the destination must keep every retained lease within its lender's lifetime");
        return false;
    }

    public OwnershipState Complete(OwnershipState entering, OwnershipState after, List<Use> allowed)
    {
        switch(Call.Storage)
        {
            case SlotChange when allowed.Count != Call.Uses.Length:
                return entering;
            case ForwardLoan loan when allowed.Any(use => use.Place == loan.Source && use.Action == UseAction.Borrow):
                if(loan is GrowArray && !loan.Source.IsField
                    && !entering.Carried.Any(pair => pair.Holder == loan.Source && pair.Lender.IsField))
                {
                    Refuse(loan.At, "growth requires the exclusive lease of one backing field on every path");
                }

                after = after.ForwardLoan(loan.Source, loan.Destination, loan.At, loan is GrowArray);
                break;
            case CarryLoans carry when Call.Starts is [var result]:
                after = after.BoundResult(carry.Sources, result);
                break;
            case InvalidateGuards:
                after = after.ForgetGuards();
                break;
            case ProveSlot proven:
                after = after.Prove(proven.Proof);
                break;
        }

        return after.Starting(Call.Starts);
    }

    private void Refuse(object at, string reason)
    {
        Rows?.Add(new RowRefusal(RowReason.RetainedArrayLease, at, reason));
    }
}