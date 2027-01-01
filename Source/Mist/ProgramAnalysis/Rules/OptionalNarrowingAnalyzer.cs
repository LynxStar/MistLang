using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class OptionalNarrowingAnalyzer : IProgramAnalyzer
{
    public string Id => "optional-narrowing";

    public void Analyze(AnalysisContext context)
    {
        var lifted = new LiftedReturns(context.Graphs, context.GraphOf);
        var effects = new FieldEffects(context.Graphs);
        var reported = new HashSet<LocalReferenceExpression>(ReferenceEqualityComparer.Instance);
        var narrowedBodies = context.Nodes.OfType<LocalReferenceExpression>().Where(read => read.IsNarrowed)
            .Select(context.RootOf).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach(var root in context.Bodies)
        {
            if(!narrowedBodies.Contains(root.Root))
            {
                continue;
            }

            var parameters = root.Member switch
            {
                Method method => method.ParametersList,
                Indexer indexer => indexer.ParametersList,
                _ => [],
            };
            FactFlow.CheckOptionalReads(context.Graphs, root.Root, context.GraphOf(root), BodyHolders.Of(root.Root, context.Graphs), lifted, effects, parameters, read =>
            {
                if(reported.Add(read))
                {
                    context.Report(ProgramAnalysisDiagnostics.OptionalNarrowingInvalidated, read.Node, [read], new NameValue(read.Local.Name));
                }
            });
        }
    }
}