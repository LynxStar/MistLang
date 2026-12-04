using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class OwnedCompositeAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var reportedDeclarations = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);

        foreach(var application in context.Model.CompositeApplications)
        {
            if(application.Kind is CompositeKind.Union or CompositeKind.Tuple && !application.FromLiteral
                && !application.ThroughAlias && !application.Parts.All(DeclarationClosings.IsClosed)
                && OwnedFieldTypes.CompositeRefusal(application.Kind, application.Parts, clones) is { } refusal
                && reportedDeclarations.Add(application.Node))
            {
                Report(context, refusal, application.Node, []);
            }
        }

        foreach(var tuple in context.Nodes.OfType<TupleLiteralExpression>())
        {
            if(!DeclarationClosings.IsClosed(tuple.Type) && OwnedFieldTypes.CompositeRefusal(tuple.Type, clones) is { } refusal
                && reportedDeclarations.Add(tuple.Node))
            {
                Report(context, refusal, tuple.Node, [tuple]);
            }
        }

        foreach(var (node, refusal) in OwnedFieldTypes.ClosedCompositeRefusals(context.Model.ClosedTypes, clones))
        {
            Report(context, refusal, node, []);
        }
    }

    private static void Report(AnalysisContext context, OwnedFieldTypes.CompositeMember refusal, SyntaxNode node, Expression[] about)
    {
        context.Report(
            ProgramAnalysisDiagnostics.OwnedCompositeMember, node, about,
            new EnumValue(refusal.Kind == CompositeKind.Union ? "union" : "tuple"), DiagnosticSnapshot.Type(refusal.Owned), DiagnosticSnapshot.Type(refusal.Member), new NameValue(refusal.Predicate));
    }
}