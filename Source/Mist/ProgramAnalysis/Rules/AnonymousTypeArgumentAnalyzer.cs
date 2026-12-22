using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Refuses a type argument with no denotable name (anonymous-types Requirements 4.7 and 10.3). A call is judged after
/// the values it is made on, so a chain over one anonymous type is refused where the type first becomes an argument
/// and the calls after it stay silent. An operator and a collection element close parameters too, and only the
/// closure registry holds what they were closed with.
/// </summary>
internal sealed class AnonymousTypeArgumentAnalyzer : IProgramAnalyzer
{
    public string Id => "anonymous-type-arguments";

    public void Analyze(AnalysisContext context)
    {
        var judged = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var sites = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);

        foreach(var expression in context.Nodes.OfType<Expression>())
        {
            Judge(context, expression, judged, sites);
        }

        foreach(var closing in context.Model.ConstructorConstraintClosures.Closings)
        {
            if(AnonymousTypeArguments.HasNoName(closing.Argument) && context.IsInSource(closing.Node) && sites.Add(closing.Node))
            {
                context.Report(ProgramAnalysisDiagnostics.AnonymousTypeArgument, closing.Node, [],
                    DiagnosticSnapshot.Type(closing.Argument), new NameValue(closing.Parameter.Name));
            }
        }
    }

    private static void Judge(AnalysisContext context, Expression expression, HashSet<Expression> judged, HashSet<SyntaxNode> sites)
    {
        if(!judged.Add(expression))
        {
            return;
        }

        var inputs = FailureDependency.Inputs(expression).ToList();
        foreach(var input in inputs)
        {
            Judge(context, input, judged, sites);
        }

        if(AnonymousTypeArguments.Refused(expression) is var (parameter, argument) && sites.Add(expression.Node))
        {
            context.Refuse(expression, ProgramAnalysisDiagnostics.AnonymousTypeArgument, inputs,
                DiagnosticSnapshot.Type(argument), new NameValue(parameter.Name));
        }
    }
}