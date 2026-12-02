namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// A refusal a row makes itself because the node asks for something no action exists for, so the two tables
/// are never consulted (ownership-v3 design, "Reports"). <see cref="Subject"/> is the operand it is about.
/// </summary>
internal readonly record struct RowRefusal(RowReason Reason, object At, object? Subject = null);