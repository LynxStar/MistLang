using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class RepeatedRefinementClauseTests
{
    [Fact]
    public void EveryAdhocClauseAfterTheFirstOnANameIsRepeated()
    {
        var first = Adhoc("x", 12);
        var second = Adhoc("x", 30);
        var third = Adhoc("x", 48);

        var repeated = ConstraintResolver.RepeatedRefinements([first, second, third]);

        Assert.Equal(2, repeated.Count);
        Assert.Contains(second, repeated);
        Assert.Contains(third, repeated);
        Assert.DoesNotContain(first, repeated);
    }

    [Fact]
    public void TheFirstClauseOnANameIsKeptWhereverItsRepeatSits()
    {
        var first = Adhoc("N", 12);
        var other = Adhoc("y", 30);
        var repeat = Adhoc("N", 48);

        var repeated = ConstraintResolver.RepeatedRefinements([first, other, repeat]);

        Assert.Same(repeat, Assert.Single(repeated));
    }

    [Fact]
    public void AdhocClausesOnDifferentNamesRepeatNothing()
    {
        var repeated = ConstraintResolver.RepeatedRefinements([Adhoc("x", 12), Adhoc("y", 30), Adhoc("N", 48)]);

        Assert.Empty(repeated);
    }

    [Fact]
    public void AGenericClauseOnTheSameNameIsNotARefinement()
    {
        var generic = BindingFragments.At<GenericConstraintClauseWhereClauseNode>(12);
        generic.Name = BindingFragments.Token("N");

        var repeated = ConstraintResolver.RepeatedRefinements([generic, Adhoc("N", 30)]);

        Assert.Empty(repeated);
    }

    [Fact]
    public void NoClausesRepeatNothing()
    {
        Assert.Empty(ConstraintResolver.RepeatedRefinements(default));
        Assert.Empty(ConstraintResolver.RepeatedRefinements(ImmutableArray<WhereClauseNode>.Empty));
    }

    private static AdhocRefinementConstraintWhereClauseNode Adhoc(string name, int offset)
    {
        var clause = BindingFragments.At<AdhocRefinementConstraintWhereClauseNode>(offset);
        clause.Name = BindingFragments.Token(name);
        clause.Predicate = BindingFragments.At<AndPatternNode>(offset + 2);
        return clause;
    }
}