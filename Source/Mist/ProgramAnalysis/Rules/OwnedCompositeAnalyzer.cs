using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class OwnedCompositeAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var reported = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);
        var interner = context.Model.TypeInterner;
        var uses = new List<ScopedTypeUse>();

        foreach(var application in context.Model.CompositeApplications.Where(application => application.Kind is CompositeKind.Union or CompositeKind.Tuple))
        {
            if(!application.FromLiteral && OwnedFieldTypes.CompositeRefusal(application.Kind, application.Parts, clones) is { } refusal)
            {
                Report(context, reported, refusal, application.Node, []);
            }

            if(!application.ThroughAlias)
            {
                var type = application.Kind == CompositeKind.Union
                    ? interner.GetOrCreateUnionType(application.Parts)
                    : interner.GetOrCreateTupleType(application.Parts);
                uses.Add(new ScopedTypeUse(type, application.Node, application.BoundIn));
            }
        }

        var aliases = context.Types.OfType<TypeAlias>().ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var closing in context.Model.TypeClosings)
        {
            if(!aliases.Contains(closing.Definition) || closing.Resolve(interner) is not { } type)
            {
                continue;
            }

            if(OwnedFieldTypes.CompositeRefusal(type, clones) is { } refusal)
            {
                Report(context, reported, refusal, closing.Node, []);
            }

            uses.Add(new ScopedTypeUse(type, closing.Node, closing.BoundIn));
        }

        foreach(var (node, refusal) in OwnedFieldTypes.ClosedCompositeRefusals(
            uses, context.Model.MemberClosings, interner, clones, context.Model.ConstructionDependencies))
        {
            Report(context, reported, refusal, node, []);
        }

        foreach(var node in context.Nodes)
        {
            if(node is TupleLiteralExpression tuple && OwnedFieldTypes.CompositeRefusal(tuple.Type, clones) is { } refusal)
            {
                Report(context, reported, refusal, tuple.Node, [tuple]);
            }
        }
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