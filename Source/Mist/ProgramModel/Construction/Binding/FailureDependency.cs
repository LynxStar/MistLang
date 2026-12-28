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
        var operation = OperationFailure.Of(value);
        return operation.Pending || (!operation.Inputs.IsEmpty && Inputs(operation).Any(NeedsAnalysis));
    }

    public static IEnumerable<Expression> Inputs(Expression value)
    {
        var operation = OperationFailure.Of(value);
        return operation.Inputs.IsEmpty ? [] : Inputs(operation);
    }

    private static IEnumerable<Expression> Inputs(OperationFailure operation)
    {
        foreach(var input in operation.Inputs)
        {
            if(input.Role is FailureRole.PriorAndAnalysis or FailureRole.AnalysisOnly or FailureRole.ThroughResultSlot)
            {
                yield return input.Value;
            }
        }
    }
}