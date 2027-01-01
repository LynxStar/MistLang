using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PatternSuspensionAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var body in context.Bodies)
        {
            if(!BodyWalker.DescendantsAndSelf(body.Root).Any(node => node is TypeTestPattern { Binding: { } binding }
                && RefStructs.Is(binding.Type) && LocalLifetimes.IsRelevant(context.Graphs, binding.Type)))
            {
                continue;
            }

            var graph = context.GraphOf(body);
            var plan = LocalLifetimes.Plan(context.Graphs, body.Root, graph: graph, member: body.Member);
            foreach(var lifetime in PatternSuspensions.Conflicts(graph, plan))
            {
                var site = lifetime.Site;
                context.Report(ProgramAnalysisDiagnostics.RefStructPatternAcrossAwait, site.Pattern.Node, [site.Scrutinee],
                    new NameValue(site.Binding.Name));
            }
        }
    }
}