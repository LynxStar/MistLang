namespace Mist.ProgramAnalysis.Ownership;

internal enum RowReason
{
    Shared,

    AssignmentValueUsed,

    Captured,

    NotAnOwningSlot,

    PassedByRef,

    OwnedLocationAliasedByRef,

    RefResultOutlivesFieldGrant,

    MemberBoundByPattern,

    ClrMemberOnOwnedValue,

    ObligationPassedToClr,

    ClrResultUnproven,

    PendingTaskEscapes,

    LeaseOfUnownedValue,

    LeaseNameAssigned,
}