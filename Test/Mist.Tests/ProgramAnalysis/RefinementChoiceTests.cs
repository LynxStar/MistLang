using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefinementChoiceTests
{
    private readonly HandBuiltRefinements h = new();

    [Fact]
    public void AnUnprovenValueSelectsThePlainEntryEvenWhenTheFactoryNeedsNoHint()
    {
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var value = HandBuiltRefinements.Local(h.Int);
        var destination = RefinementDestination.Bind(value, new UnionType([positive, h.Int]));

        var choice = RefinementDecision.Choose(destination, Admitted.Everything, null, null, LiteralPredicates.MatchLimit, PlainEntry.Factory);

        Assert.Same(h.Int, choice.Selected);
        Assert.Null(choice.Spelled);
        Assert.Null(choice.Failure);
    }

    [Fact]
    public void NamingAnAlternativeUsesTheProofAlreadyObtainedForIt()
    {
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        var wide = h.Built.Type("Int64");
        var big = h.Refine(wide, ComparisonKind.GreaterThan, 10L, "Big");
        var value = HandBuiltRefinements.Local(h.Int);
        var destination = RefinementDestination.Bind(value, new UnionType([small, big, wide]));
        var proof = new Proven();
        var visits = new List<string>();

        var choice = RefinementDecision.Choose(destination, Admitted.Everything, null, null, LiteralPredicates.MatchLimit, PlainEntry.Conversion,
            candidate =>
            {
                visits.Add(candidate.Type.Name);
                return ReferenceEquals(candidate.Type, big) ? proof : null;
            });

        Assert.Equal(["Small", "Big"], visits);
        Assert.Same(big, choice.Selected);
        Assert.Same(big, choice.Spelled);
        Assert.Same(proof, choice.Evidence?.Proof);
    }

    [Fact]
    public void TheFirstExhaustedProofTakesPrecedenceOverAnEarlierMissingProof()
    {
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        var big = h.Refine(h.Int, ComparisonKind.GreaterThan, 10L, "Big");
        var evenBigger = h.Refine(h.Int, ComparisonKind.GreaterThan, 20L, "EvenBigger");
        var value = HandBuiltRefinements.Local(h.Int);
        var destination = RefinementDestination.Bind(value, new UnionType([small, big, evenBigger]));

        var choice = RefinementDecision.Choose(destination, Admitted.Everything, null, null, LiteralPredicates.MatchLimit, PlainEntry.Factory,
            candidate => ReferenceEquals(candidate.Type, small) ? null : new Exhausted());

        Assert.Null(choice.Selected);
        Assert.Same(big, choice.Failure?.Candidate.Type);
        _ = Assert.IsType<Exhausted>(choice.Failure?.Proof);
    }

    [Fact]
    public void ARefusedDeclarationDoesNotDemandAnotherProof()
    {
        var value = HandBuiltRefinements.Local(h.String);
        var destination = RefinementDestination.Bind(value, h.Regex("["));

        var choice = RefinementDecision.Choose(destination, Admitted.Everything, null, null, LiteralPredicates.MatchLimit, PlainEntry.Factory);

        Assert.Equal(RefinementStatus.RefusedDeclaration, choice.Evidence?.Status);
        Assert.Null(choice.Failure);
    }

    [Fact]
    public void ARefusalCarriesTheLiteralThatFailedThePredicate()
    {
        var value = HandBuiltRefinements.Local(h.String);
        var destination = RefinementDestination.Bind(value, h.Regex("[0-9]+"));
        var literal = new LiteralValue("wrong", h.String.FullyQualifiedName);

        var choice = RefinementDecision.Choose(destination, Admitted.Everything, literal, null, LiteralPredicates.MatchLimit, PlainEntry.Factory);

        Assert.Equal(RefinementStatus.Violated, choice.Failure?.Status);
        Assert.Same(literal, choice.Failure?.Violation);
    }
}