namespace Mist.ProgramAnalysis.Ownership;

internal enum RowReason
{
    Shared,

    AssignmentValueUsed,

    Captured,

    OwnedStructCopyUnavailable,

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