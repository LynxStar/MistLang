namespace Mist.ProgramAnalysis.Ownership;

internal enum RowReason
{
    Shared,

    ArrayElementAccess,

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