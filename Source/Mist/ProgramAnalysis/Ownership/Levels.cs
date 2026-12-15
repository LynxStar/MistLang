using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// A member's level on <c>this</c> and the action a parameter's Tier is, as ownership-v3 Requirement 21.4 and
/// 21.6 state them. Every input is something the declaration writes or the member proved from its own body,
/// so a caller is judged without the body of what it calls.
/// </summary>
internal static class Levels
{
    public static ThisTier OfMethod(ThisTier? written, ThisTier inferred)
    {
        return AtLeastReadonlyRef(written ?? inferred);
    }

    public static ThisTier OfDrop(ThisTier? written, ThisTier inferred)
    {
        return OfMethod(written, inferred < ThisTier.Borrowed ? ThisTier.Borrowed : inferred);
    }

    public static ThisTier OfAbstractMember(ThisTier? written, Promise writtenPromise)
    {
        return AtLeastReadonlyRef(written ?? (writtenPromise.Readonly ? ThisTier.ReadonlyRef : ThisTier.Borrowed));
    }

    public static ThisTier OfGetter(bool auto, Promise written, Promise inferred, ThisTier bodyNeeds)
    {
        if(auto || written.Readonly)
        {
            return ThisTier.ReadonlyRef;
        }

        return inferred.Readonly && bodyNeeds <= ThisTier.ReadonlyRef ? ThisTier.ReadonlyRef : ThisTier.Borrowed;
    }

    public static ThisTier OfSetter()
    {
        return ThisTier.Borrowed;
    }

    public static UseAction? OfArgument(ParameterModifier parameter)
    {
        return parameter switch
        {
            { IsRef: true, Ownership: OwnershipKind.Owned or OwnershipKind.Frozen } => null,
            { Ownership: OwnershipKind.Owned } => UseAction.Move,
            { IsRef: true, Ownership: OwnershipKind.Borrowed } => UseAction.SlotBorrow,
            { Ownership: OwnershipKind.Borrowed } => UseAction.Borrow,
            { Ownership: OwnershipKind.Frozen } => UseAction.Freeze,
            { IsRef: true, IsReadonly: true } => UseAction.LiveView,
            _ => null,
        };
    }

    private static ThisTier AtLeastReadonlyRef(ThisTier level)
    {
        return level < ThisTier.ReadonlyRef ? ThisTier.ReadonlyRef : level;
    }
}