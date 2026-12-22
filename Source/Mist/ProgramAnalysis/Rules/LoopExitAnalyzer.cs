using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class LoopExitAnalyzer : IProgramAnalyzer
{
    public string Id => "loop-exit-checks";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            foreach(var stray in OutsideLoops(root.Root))
            {
                if(stray.Node is { } node)
                {
                    context.Report(ProgramAnalysisDiagnostics.BreakOutsideLoop, node, []);
                }
            }
        }
    }

    public static IEnumerable<BreakStatement> OutsideLoops(object root)
    {
        return BodyWalker.DescendantsAndSelf(root, false, InLoop)
            .Where(entry => entry is { Node: BreakStatement, State: false })
            .Select(entry => (BreakStatement)entry.Node);
    }

    private static bool InLoop(object node, bool enclosing)
    {
        return node switch
        {
            WhileStatement or ForStatement or ForEachStatement => true,
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression => false,
            _ => enclosing,
        };
    }
}