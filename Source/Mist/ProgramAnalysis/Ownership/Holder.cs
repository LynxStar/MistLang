namespace Mist.ProgramAnalysis.Ownership;

internal enum Holder
{
    Owner,

    BorrowedRef,

    Borrowed,

    Frozen,

    ReadonlyRef,

    Dropping,
}