using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool ReportsPatternSuspension(object root, IEnumerable<RelevantPatternLifetime> bindings, DiagnosticBag diagnostics)
    {
        var stackBindings = bindings.Where(lifetime => RefStructs.Is(lifetime.Site.Binding.Type)).ToList();
        if(blockingAwaits || stackBindings.Count == 0 || !ContainsAwait(root))
        {
            return false;
        }

        var graph = EmissionFlow.Graphs.GraphOf(root);
        var deferred = DeferredAwaits(AsyncCallGraph.OwnNodes(root));
        var conflicts = PatternSuspensions.Conflicts(graph, LifetimeLowering.Active, LoweredAwait, deferred);
        var reported = false;
        foreach(var lifetime in stackBindings.Where(conflicts.Contains))
        {
            diagnostics.ReportAtNodeTyped(ProgramAnalysisDiagnostics.RefStructPatternAcrossAwait, lifetime.Site.Pattern.Node, null,
                new NameValue(lifetime.Site.Binding.Name));
            reported = true;
        }

        return reported;
    }

    internal static bool LoweredAwait(FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Evaluate, Node: Expression expression } => CompletesPromoted(expression),
            { Kind: FlowStepKind.End, Node: ExpressionStatement statement } => DropInsertion.CompletesConditionalTaskImmediately(statement.Expression),
            _ => false,
        };
    }
}