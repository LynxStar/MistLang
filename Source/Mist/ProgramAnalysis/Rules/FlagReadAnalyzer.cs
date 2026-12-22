using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class FlagReadAnalyzer : IProgramAnalyzer
{
    public string Id => "flag-read";

    public void Analyze(AnalysisContext context)
    {
        foreach(var read in context.Nodes.OfType<FlagReadExpression>())
        {
            if(FlagReadDecision.NamesNoFlag(read.Flags))
            {
                context.Report(ProgramAnalysisDiagnostics.IndexNamesNoFlag, read.Flags.Node, [read.Flags],
                    new NameValue(RefinementFindings.Display(read.Flags)), new NameValue(FlagReadDecision.Spelled(read.Receiver)));
            }
        }
    }
}