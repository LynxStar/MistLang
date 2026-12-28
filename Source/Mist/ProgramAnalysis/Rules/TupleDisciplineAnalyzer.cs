using Mist.ProgramAnalysis.Content;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class TupleDisciplineAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var site in DeclarationSites.Of(context))
        {
            if(site is { At: { } at } && Refuses(site) && context.IsInSource(at))
            {
                Report(context, at, Holder(site), site.Type);
            }
        }

        Dictionary<object, object>? parents = null;
        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Local: { DeclarationNode: { } at } local } when Written(at)
                    && OwnedTypes.UndroppedTuple(local.Type) && context.IsInSource(at):
                    Report(context, at, $"local '{local.Name}'", local.Type);
                    break;

                case TupleLiteralExpression literal when OwnedTypes.UndroppedTuple(literal.Type) && context.IsInSource(literal.Node):
                    parents ??= Parents(context.Nodes);
                    if(!Deconstructions.IsSplit(literal, parents))
                    {
                        Report(context, literal.Node, "a tuple literal", literal.Type);
                    }

                    break;
            }
        }
    }

    private static Dictionary<object, object> Parents(IReadOnlyList<object> nodes)
    {
        var parents = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach(var node in nodes)
        {
            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                _ = parents.TryAdd(child, node);
            }
        }

        return parents;
    }

    public static bool Refuses(DeclarationSite site)
    {
        return Judged(site.Kind) && OwnedTypes.UndroppedTuple(site.Type);
    }

    private static bool Judged(SiteKind kind)
    {
        return kind is SiteKind.Parameter or SiteKind.OperatorParameter or SiteKind.IndexerParameter or SiteKind.LambdaParameter
            or SiteKind.Return or SiteKind.OperatorResult or SiteKind.CastResult or SiteKind.LocalFunctionResult
            or SiteKind.Property or SiteKind.Indexer;
    }

    private static bool Written(SyntaxNode declaration)
    {
        return declaration is TypedVariableDeclarationVariableDeclarationStatementNode or ForInitializerVariableDeclarationForInitializerNode;
    }

    private static string Holder(DeclarationSite site)
    {
        return site.Kind switch
        {
            SiteKind.Return or SiteKind.OperatorResult or SiteKind.CastResult or SiteKind.LocalFunctionResult
                or SiteKind.Property or SiteKind.Indexer => $"the result of '{site.Name}'",
            _ => $"parameter '{site.Name}'",
        };
    }

    private static void Report(AnalysisContext context, SyntaxNode at, string holder, IMistType type)
    {
        var discipline = OwnedTypes.DisciplineOf(type) switch
        {
            SubstructuralDiscipline.Linear => "linear",
            SubstructuralDiscipline.Affine => "affine",
            _ => "relevant",
        };

        context.Report(ProgramAnalysisDiagnostics.TupleDisciplineGap, at, [], new NameValue(holder), DiagnosticSnapshot.Type(type), new EnumValue(discipline));
    }
}