using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A generic alias's closing is recorded with only the arguments it closed, so its expansion is judged at the closing,
/// and only when the alias's own body is clean, which was judged where it was written.
/// </summary>
internal sealed class OwnedCompositeAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var reported = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);

        foreach(var application in context.Model.CompositeApplications.Where(application => application.Kind is CompositeKind.Union or CompositeKind.Tuple))
        {
            if(OwnedFieldTypes.CompositeRefusal(application.Kind, application.Parts, clones) is { } refusal)
            {
                Report(context, reported, refusal, application.Node, []);
            }
        }

        var aliases = AliasesByParameter(context.Types);
        var judged = new HashSet<(TypeAlias, TypeSubstitution)>();
        var closures = context.Model.ConstructorConstraintClosures;

        foreach(var closing in closures.Closings.Concat(closures.OpenClosings))
        {
            if(!aliases.TryGetValue(closing.Parameter, out var alias) || alias.AliasedType is not { } aliased || !judged.Add((alias, closing.Closing))
                || !context.IsInSource(closing.Node) || OwnedFieldTypes.CompositeRefusal(aliased, clones) is not null)
            {
                continue;
            }

            var closed = closing.Closing.Apply(aliased, context.Model.TypeInterner);

            if(OwnedFieldTypes.CompositeRefusal(closed, clones) is { } refusal)
            {
                Report(context, reported, refusal, closing.Node, []);
            }
        }

        foreach(var node in context.Nodes)
        {
            if(node is TupleLiteralExpression { IsTargetTyped: false } tuple && OwnedFieldTypes.CompositeRefusal(tuple.Type, clones) is { } refusal)
            {
                Report(context, reported, refusal, tuple.Node, [tuple]);
            }
        }
    }

    private static Dictionary<TypeParameter, TypeAlias> AliasesByParameter(IReadOnlyList<MistType> types)
    {
        var aliases = new Dictionary<TypeParameter, TypeAlias>(ReferenceEqualityComparer.Instance);

        foreach(var alias in types.OfType<TypeAlias>())
        {
            foreach(var parameter in alias.TypeParametersList)
            {
                aliases[parameter] = alias;
            }
        }

        return aliases;
    }

    private static void Report(
        AnalysisContext context, HashSet<SyntaxNode> reported, OwnedFieldTypes.CompositeMember refusal, SyntaxNode node, Expression[] about)
    {
        if(reported.Add(node))
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedCompositeMember, node, about,
                new EnumValue(refusal.Kind == CompositeKind.Union ? "union" : "tuple"), DiagnosticSnapshot.Type(refusal.Owned), DiagnosticSnapshot.Type(refusal.Member), new NameValue(refusal.Predicate));
        }
    }
}