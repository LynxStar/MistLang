using System.Collections.Frozen;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The state table and the holder table of ownership-v3 Requirement 21.2 and 21.3, held as data so that a
/// cell changes only where the requirement does.
/// </summary>
internal static class OwnershipTable
{
    private static readonly FrozenDictionary<PlaceState, UseAction[]> ByState = new Dictionary<PlaceState, UseAction[]>
    {
        [PlaceState.Live] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze, UseAction.Borrow, UseAction.SlotBorrow, UseAction.Move, UseAction.Replace, UseAction.Exchange, UseAction.End],
        [PlaceState.LentReadonly] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze],
        [PlaceState.LentFrozen] = [UseAction.Read, UseAction.LiveView, UseAction.Freeze],
        [PlaceState.LentRef] = [],
        [PlaceState.Moved] = [UseAction.Replace, UseAction.End],
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<Holder, UseAction[]> ByHolder = new Dictionary<Holder, UseAction[]>
    {
        [Holder.Owner] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze, UseAction.Borrow, UseAction.SlotBorrow, UseAction.Move, UseAction.Replace, UseAction.Exchange, UseAction.End],
        [Holder.BorrowedRef] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze, UseAction.Borrow, UseAction.SlotBorrow, UseAction.Replace, UseAction.Exchange],
        [Holder.Borrowed] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze, UseAction.Borrow],
        [Holder.Frozen] = [UseAction.Read, UseAction.LiveView, UseAction.Freeze],
        [Holder.ReadonlyRef] = [UseAction.Read, UseAction.LiveView],
        [Holder.Dropping] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze, UseAction.Borrow, UseAction.SlotBorrow, UseAction.Move, UseAction.Replace, UseAction.Exchange, UseAction.End],
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<Holder, UseAction[]> OnAnyFieldOnly = new Dictionary<Holder, UseAction[]>
    {
        [Holder.Owner] = [],
        [Holder.BorrowedRef] = [],
        [Holder.Borrowed] = [UseAction.SlotBorrow, UseAction.Replace, UseAction.Exchange],
        [Holder.Frozen] = [],
        [Holder.ReadonlyRef] = [],
        [Holder.Dropping] = [],
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<Holder, UseAction[]> OnItsOwnFieldsOnly = new Dictionary<Holder, UseAction[]>
    {
        [Holder.Owner] = [],
        [Holder.BorrowedRef] = [],
        [Holder.Borrowed] = [],
        [Holder.Frozen] = [],
        [Holder.ReadonlyRef] = [],
        [Holder.Dropping] = [UseAction.Move],
    }.ToFrozenDictionary();

    public static bool StateAllows(PlaceState state, UseAction action)
    {
        return ByState[state].Contains(action);
    }

    public static bool HolderAllows(Holder holder, UseAction action, int fieldsFollowed)
    {
        if(fieldsFollowed == 0)
        {
            return ByHolder[holder].Contains(action);
        }

        return (fieldsFollowed == 1 && OnItsOwnFieldsOnly[holder].Contains(action))
            || OnAnyFieldOnly[holder].Contains(action)
            || (action is not (UseAction.Move or UseAction.End) && ByHolder[holder].Contains(action));
    }

    public static PlaceState Lent(Holder grant)
    {
        return grant switch
        {
            Holder.ReadonlyRef => PlaceState.LentReadonly,
            Holder.Frozen => PlaceState.LentFrozen,
            Holder.Borrowed or Holder.BorrowedRef => PlaceState.LentRef,
            _ => throw new ArgumentOutOfRangeException(nameof(grant), grant, "Only a Lease's Tier is a grant."),
        };
    }

    public static Holder? Granted(UseAction action)
    {
        return action switch
        {
            UseAction.LiveView => Holder.ReadonlyRef,
            UseAction.Freeze => Holder.Frozen,
            UseAction.Borrow => Holder.Borrowed,
            UseAction.SlotBorrow => Holder.BorrowedRef,
            _ => null,
        };
    }

    public static UseAction? Lends(Holder tier)
    {
        return tier switch
        {
            Holder.ReadonlyRef => UseAction.LiveView,
            Holder.Frozen => UseAction.Freeze,
            Holder.Borrowed => UseAction.Borrow,
            Holder.BorrowedRef => UseAction.SlotBorrow,
            _ => null,
        };
    }

    public static UseAction Receiver(ThisTier level)
    {
        return level switch
        {
            ThisTier.ReadonlyRef => UseAction.LiveView,
            ThisTier.Frozen => UseAction.Freeze,
            ThisTier.Borrowed => UseAction.Borrow,
            ThisTier.Owned => UseAction.Move,
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "A member of an owned type has a level."),
        };
    }
}