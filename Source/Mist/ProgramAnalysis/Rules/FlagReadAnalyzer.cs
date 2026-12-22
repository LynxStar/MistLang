using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class FlagReadAnalyzer : IProgramAnalyzer
{
    public string Id => "flag-read";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case FlagReadExpression read:
                    Judge(context, read.Receiver, read.Flags);
                    break;

                case CompoundAssignmentExpression { Value: FlagChangeExpression change } write:
                    Judge(context, write.Target, change.Flags);
                    break;
            }
        }
    }

    private static void Judge(AnalysisContext context, Expression receiver, Expression flags)
    {
        if(FlagReadDecision.NamesNoFlag(flags))
        {
            context.Report(ProgramAnalysisDiagnostics.IndexNamesNoFlag, flags.Node, [flags],
                new NameValue(RefinementFindings.Display(flags)), new NameValue(FlagReadDecision.Spelled(receiver)));
        }
    }
}