using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Model.Statements;

/// <summary>
/// One kind for both <c>var (a, b) = pair;</c> and <c>(int a, string b) = pair;</c>, which differ only in
/// where each target's type came from, not in what the statement does.
/// </summary>
internal sealed class TupleDeconstructionStatement(
    IReadOnlyList<LocalVariable> targets,
    Expression initializer,
    IReadOnlyList<ImplicitConversionExpression?>? elementConversions = null) : Statement
{
    public IReadOnlyList<LocalVariable> Targets { get; } = targets;

    public Expression Initializer { get; } = initializer;

    /// <summary>
    /// For a source whose tier is still to be inferred, the source taken apart into a clone of each owned element, which
    /// is what the deconstruction takes when the source turns out a lease (ownership-v3 Requirements 6.5 and 10.5);
    /// <see cref="ProgramAnalysis.LocalOwnership.Taken"/> answers which of the two it takes.
    /// </summary>
    public TupleLiteralExpression? LeaseSplit { get; init; }

    public IReadOnlyList<ImplicitConversionExpression?> ElementConversions { get; } = elementConversions ?? [.. targets.Select(_ => (ImplicitConversionExpression?)null)];
}