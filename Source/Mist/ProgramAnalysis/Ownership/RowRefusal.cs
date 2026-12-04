using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Ownership;

internal sealed record SetterInput(object Member);

/// <summary>
/// A refusal a row makes itself because the node asks for something no action exists for, so the two tables
/// are never consulted (ownership-v3 design, "Reports"). <see cref="Subject"/> is the one thing its report names
/// that <see cref="At"/> and what takes it do not: the destination, the member, the lender or the captured name.
/// </summary>
internal readonly record struct RowRefusal(RowReason Reason, object At, object? Subject = null);

internal readonly record struct Passed(object? Member, Parameter Parameter);

internal readonly record struct Lending(Place Lender, ReadThrough? Through)
{
    public static Lending By(Use use)
    {
        return new Lending(use.Place, use.For as ReadThrough?);
    }
}