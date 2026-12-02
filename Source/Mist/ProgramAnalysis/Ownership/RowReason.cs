namespace Mist.ProgramAnalysis.Ownership;

internal enum RowReason
{
    Shared,

    Captured,

    NotAnOwningSlot,

    PassedByRef,

    MemberBoundByPattern,

    ClrMemberOnOwnedValue,

    ObligationPassedToClr,

    ClrResultUnproven,

    PendingTaskEscapes,

    LeaseOfUnownedValue,

    LeaseNameAssigned,
}