using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Facts;

[Trait("Tier", "1")]
public sealed class RegexAliasDecisionTests
{
    private readonly FactValues symbols = new();
    private const string Lowercase = "[a-z]+";
    private const string EndsInZ = ".*z";

    [Fact]
    public void ARefinedAliasOverAResolvedAliasChainRequiresBothPatterns()
    {
        var h = new HandBuiltRefinements();
        var (_, target) = ResolvedAliasChain(h);

        var required = Assert.NotNull(Matching.Required(target));

        Assert.Equal([EndsInZ, Lowercase], required.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void ARefinedAliasOverAResolvedAliasChainNeedsEvidenceForBothPatterns(bool hasInheritedMatch, bool hasOuterMatch, bool expected)
    {
        var h = new HandBuiltRefinements();
        var (inherited, target) = ResolvedAliasChain(h);
        var text = symbols.Create(hasInheritedMatch ? inherited : h.String, "text", HandBuiltModel.Node());

        Assert.Equal(expected, Matching.Proven(Bag.Empty, text, target, _ => null,
            value => hasOuterMatch && value == text ? [EndsInZ] : [], LiteralPredicates.MatchLimit));
    }

    private static (RefinedType Inherited, RefinedType Target) ResolvedAliasChain(HandBuiltRefinements h)
    {
        var inherited = h.Regex(Lowercase, "Lowercase");
        var target = HandBuiltRefinements.RefinePattern(inherited, new RegexPattern(HandBuiltModel.Node(), inherited, EndsInZ), "LowercaseEndingInZ");
        return (inherited, target);
    }
}