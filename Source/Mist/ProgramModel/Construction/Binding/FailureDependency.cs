using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Identifies inputs awaiting an analysis decision, without claiming they failed. ErrorType alone is
/// insufficient: an unfinished value must keep its fallback complaint if analysis finds no owner.
/// </summary>
internal static class FailureDependency
{
    public static bool NeedsAnalysis(Expression value)
    {
        return BoundFailureView.Provenance.NeedsAnalysis(value);
    }

    public static IEnumerable<Expression> Inputs(Expression value)
    {
        return BoundFailureView.Provenance.AnalysisInputs(value).Cast<Expression>();
    }
}