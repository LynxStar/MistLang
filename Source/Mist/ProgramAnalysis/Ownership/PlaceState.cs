namespace Mist.ProgramAnalysis.Ownership;

internal enum PlaceState
{
    Live,

    LentReadonly,

    LentFrozen,

    LentRef,

    Moved,
}