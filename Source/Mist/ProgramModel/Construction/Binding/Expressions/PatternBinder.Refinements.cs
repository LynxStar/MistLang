using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    private static void RejectEqualityBounds(SyntaxNode node, BuilderContext context)
    {
        if(EqualityBounds(node).FirstOrDefault() is { } equality)
        {
            context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseError, equality, null,
                new TextValue("A bound in a type cannot use '=='. It works only as a pattern."));
        }
    }

    private static IEnumerable<SyntaxNode> EqualityBounds(SyntaxNode node)
    {
        if(node is Generated.EqualRelationalPatternPrimaryPatternNode)
        {
            yield return node;
        }

        foreach(var child in node.Children())
        {
            foreach(var equality in EqualityBounds(child))
            {
                yield return equality;
            }
        }
    }

    internal static Pattern? TestRefinement(IMistType tested, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        return RefinementPattern.Compose(tested, node, refined => PredicateOfTest(refined, ctx, context));
    }

    /// <summary>
    /// The declaration's predicate bound again for one test, so every node under the test is that test's own. The
    /// declaration's binding is the one that reports and records: what this repeat would report or record is dropped.
    /// </summary>
    private static Pattern? PredicateOfTest(RefinedType refined, BindingContext ctx, BuilderContext context)
    {
        if(refined.Predicate is null || refined.PredicateScope is not { } declared)
        {
            return BindRefinement(refined, ctx, context);
        }

        Pattern? own = null;
        var again = new BindingContext(new BodyScope(declared), returnType: null);

        context.Diagnostics.Withhold(() => own = context.ProgramModel.Discarding(() => Predicate(refined.Declaration, again, context), keepsTree: true)).Discard();

        return own ?? throw new InvalidOperationException($"ICE: the predicate of {refined.Name} bound where it is declared and not under a test of it.");
    }
}