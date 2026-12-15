using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// A refusal a row makes itself because the node asks for something no action exists for, so the two tables
/// are never consulted (ownership-v3 design, "Reports"). <see cref="Subject"/> is the one thing its report names
/// that <see cref="At"/> and what takes it do not: the destination, the member, the lender or the captured name.
/// The report-only facts after <see cref="Subject"/> take no part in the refusal's identity.
/// </summary>
internal readonly record struct RowRefusal(
    RowReason Reason, object At, object? Subject = null, IMistType? ValueType = null, IMistType? TargetType = null, string? ValueName = null,
    Holder? Holder = null, Place? CapturedField = null, bool HasReceiverAlternatives = false, TaskEscape? Escape = null, string? ValueRole = null, RefOperandKind RefOperand = RefOperandKind.Other, object? ReportDestination = null)
{
    public bool Equals(RowRefusal other)
    {
        return Reason == other.Reason && Equals(At, other.At) && Equals(Subject, other.Subject);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Reason, At, Subject);
    }
}

internal enum ImplicitClrUse
{
    Formatting,

    ListPattern,
}

internal readonly record struct Passed(object? Member, Parameter Parameter);

internal readonly record struct Lending(Place Lender, ReadThrough? Through)
{
    public static Lending By(Use use)
    {
        return new Lending(use.Place, use.For as ReadThrough?);
    }
}

internal readonly record struct TaskEscape(string Action, string Task);

internal enum RefOperandKind
{
    Other,

    Binding,

    Receiver,

    OwningField,
}