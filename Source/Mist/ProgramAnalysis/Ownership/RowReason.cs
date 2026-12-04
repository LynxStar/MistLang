namespace Mist.ProgramAnalysis.Ownership;

internal enum RowReason
{
    Shared,

    Captured,

    NotAnOwningSlot,

    PassedByRef,

    OwnedLocationAliasedByRef,

    MemberBoundByPattern,

    ClrMemberOnOwnedValue,

    ObligationPassedToClr,

    ClrResultUnproven,

    PendingTaskEscapes,

    LeaseOfUnownedValue,

    LeaseNameAssigned,
}