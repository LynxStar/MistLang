using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class OwnershipFlow
{
    /// <summary>
    /// The nodes whose implicit context Leases (<see cref="ContextReads"/>) are judged at a step, beyond a call's own, which
    /// <see cref="JudgeArguments(State, State, object)"/> reads with its written arguments: an access or a pattern's scrutinee where
    /// it is evaluated, a setter where its assignment stores, a loop's enumerator where each iteration starts, the state there
    /// joining the one before the first, and at a block's exit each local the block drops and the value its <c>with</c> releases.
    /// </summary>
    internal static IEnumerable<object> ContextAnchors(FlowStep step)
    {
        var reads = FlowGraphs.Shared.Reads;
        IEnumerable<object> candidates = step switch
        {
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } assignment } =>
                [assignment, .. Deconstructions.Pairs(assignment).Select(pair => pair.Target).Where(target => !CallArguments.IsOperatorCall(target))],
            { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound } =>
                CallArguments.IsOperatorCall(compound) ? [compound.Target] : [compound, compound.Target],
            { Kind: FlowStepKind.Evaluate, Node: InvocationExpression or NewExpression or ObjectInitializerAssignment { Add: not null } } => [],
            { Kind: FlowStepKind.Evaluate, Node: var node } when !CallArguments.IsOperatorCall(node) => [node],
            { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop } => [loop],
            { Kind: FlowStepKind.Leave, Node: Block block } => [.. block.Statements.OfType<LocalDeclarationStatement>(), .. reads.ReleasedAt(block) is { } scope ? [scope] : Array.Empty<object>()],
            _ => [],
        };

        return candidates.Where(candidate => reads.ArgumentsOf(candidate).Count > 0);
    }
}