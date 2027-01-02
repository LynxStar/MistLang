using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class PatternBindingPlanTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(TokenKind.DISCARD, false, false, false)]
    [InlineData(TokenKind.IDENTIFIER, false, false, true)]
    [InlineData(TokenKind.IDENTIFIER, true, true, false)]
    public void OnlyAProhibitedNameReports(TokenKind kind, bool permitted, bool declare, bool refuse)
    {
        var plan = new PatternBindingPlan((int)kind, permitted, false, false, false, null);

        Assert.Equal(declare, plan.Declare);
        Assert.Equal(refuse, plan.Refuse);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AMoveKeepsTheFailedErrorAndItsPack()
    {
        var pack = new TypeParameter("Args", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };

        var plan = new PatternBindingPlan((int)TokenKind.IDENTIFIER, true, true, true, true, pack);

        Assert.True(plan.Declare);
        Assert.Equal(OwnershipKind.Owned, plan.Ownership);
        Assert.True(plan.IsFailed);
        Assert.True(plan.IsKnownResultError);
        Assert.Same(pack, plan.NarrowedPack);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EqualitySearchStopsAtTheFirstWrittenBound()
    {
        var syntax = ParsedSyntax.Parse("> 0 and == 1 and == 2", MistParser.WithPositions.ParseAndPattern);
        var first = Assert.IsType<DirectPatternUnaryPatternNode>(syntax.UnaryPatterns[0]);

        Assert.Same(first.Primary, RefinementTests.FirstEquality(syntax));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARestrictedDiscardStaysSilentAndARestrictedNameNeverEntersScope()
    {
        var f = new BindingFragments();
        var syntax = ParsedSyntax.Parse("String _ or String rejected", MistParser.WithPositions.ParsePattern);

        var result = PatternBinder.Bind(syntax, f.Built.Type("Object"), f.Binding, f.Builder);

        Assert.All(Assert.IsType<DisjunctionPattern>(result).Operands, operand => Assert.Null(operand.Binding));
        Assert.Empty(f.Scope.Locals);
        Assert.Equal(ProgramModelDiagnostics.PatternBindingNotEstablished.Number, Assert.Single(f.Diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMovingNameCarriesAnEarlierFailureIntoScope()
    {
        var f = new BindingFragments();
        var syntax = ParsedSyntax.Parse("owned String kept", MistParser.WithPositions.ParsePattern);

        var result = Assert.IsType<TypeTestPattern>(PatternBinder.Bind(syntax, f.Built.Type("Object"), f.Binding, f.Builder, scrutineeFailed: true));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(result.IsFailed);
        Assert.Same(result.Binding, f.Scope.Locals["kept"]);
        Assert.True(result.Binding!.IsFailed);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnboundMiddleStopsLookupBeforeTheBase()
    {
        var h = new HandBuiltRefinements();
        var bottom = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        var middle = HandBuiltModel.Refined(bottom, "Middle");
        var top = h.Refine(middle, ComparisonKind.LessThan, 10L);
        var visited = new List<RefinedType>();

        var result = RefinementPattern.Compose(top, HandBuiltModel.Node(), refined =>
        {
            visited.Add(refined);
            return refined.Predicate;
        });

        Assert.Null(result);
        Assert.Equal([top, middle], visited);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADeclaredPredicateThatCannotRebindFailsTheInvariant()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var refined = new RefinedType(integer, HandBuiltModel.Node(), "Broken")
        {
            Predicate = new CatchAllPattern(HandBuiltModel.Node(), integer, null),
            PredicateScope = f.Types,
        };

        var failure = Assert.Throws<InvalidOperationException>(() =>
            PatternBinder.TestRefinement(refined, HandBuiltModel.Node(), f.Binding, f.Builder));

        Assert.Equal("ICE: the predicate of Broken bound where it is declared and not under a test of it.", failure.Message);
    }
}