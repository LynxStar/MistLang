using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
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
        var interner = context.Model.TypeInterner;
        var reportedDeclarations = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);
        var written = new List<IMistType>();

        foreach(var application in context.Model.CompositeApplications)
        {
            if(application.Kind is not (CompositeKind.Union or CompositeKind.Tuple) || application.ThroughAlias)
            {
                continue;
            }

            written.Add(application.Kind == CompositeKind.Union ? interner.GetOrCreateUnionType(application.Parts) : interner.GetOrCreateTupleType(application.Parts));
            if(!application.FromLiteral && OwnedFieldTypes.CompositeRefusal(application.Kind, application.Parts, clones) is { } refusal
                && reportedDeclarations.Add(application.Node))
            {
                Report(context, refusal, application.Node, []);
            }
        }

        var aliases = context.Types.OfType<TypeAlias>().ToHashSet(ReferenceEqualityComparer.Instance);
        foreach(var closing in context.Model.TypeClosings)
        {
            if(aliases.Contains(closing.Definition)
                && !DeclarationClosings.IsClosed(interner.GetOrCreateConstructedType(closing.Definition, closing.Arguments, closing.Enclosing))
                && OwnedFieldTypes.CompositeRefusal(closing, clones, interner) is { } refusal
                && reportedDeclarations.Add(closing.Node))
            {
                Report(context, refusal, closing.Node, []);
            }
        }

        foreach(var tuple in context.Nodes.OfType<TupleLiteralExpression>())
        {
            written.Add(tuple.Type);
            if(OwnedFieldTypes.CompositeRefusal(tuple.Type, clones) is { } refusal && reportedDeclarations.Add(tuple.Node))
            {
                Report(context, refusal, tuple.Node, [tuple]);
            }
        }

        foreach(var (node, refusal) in OwnedFieldTypes.ClosedCompositeRefusals(context.Model.ClosedTypes, clones, written))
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