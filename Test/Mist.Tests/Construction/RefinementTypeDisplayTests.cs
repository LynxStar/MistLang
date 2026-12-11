using Mist.Generated;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class RefinementTypeDisplayTests
{
    [Fact]
    public void AnonymousRefinementDisplaysItsBaseKeyword()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var refinement = new RefinedType(integer, new AndPatternNode());

        Assert.Equal("int", TypeDisplay.Mist(refinement));
    }

    [Fact]
    public void AnonymousRefinementOverANamedRefinementPreservesTheBaseName()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var adult = new RefinedType(integer, new SimpleRefinementPredicateRefinementPredicateNode(), "AdultAge");
        var constrained = new RefinedType(adult, new AndPatternNode());

        Assert.Equal("AdultAge", TypeDisplay.Mist(adult));
        Assert.Equal("AdultAge", TypeDisplay.Mist(constrained));
    }

    [Fact]
    public void SubstitutedNamedRefinementDisplaysItsClosedBase()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var box = new ClassType("Box<>", "Probe", null, null, null);
        var declared = new RefinedType(new ConstructedType(box, [parameter]), new SimpleRefinementPredicateRefinementPredicateNode(), "NonEmpty<>");
        var closed = new RefinedType(declared, new ConstructedType(box, [integer]));

        Assert.Equal("Box<int>", TypeDisplay.Mist(closed));
    }
}