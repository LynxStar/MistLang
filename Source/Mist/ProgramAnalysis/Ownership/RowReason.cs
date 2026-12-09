namespace Mist.ProgramAnalysis.Ownership;

internal enum RowReason
{
    Shared,

    ArrayElementAccess,

    RetainedArrayLease,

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