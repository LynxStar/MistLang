using Mist.ProgramAnalysis.Facts;
using Mist.Tests.Helpers;
using static Mist.Tests.ProgramAnalysis.Facts.FactModel;

namespace Mist.Tests.ProgramAnalysis.Facts;

[Trait("Tier", "1")]
public sealed class BooleanInitializerPolarityTests
{
    [Fact]
    public void AFalseInequalityFlagCarriesEqualityAndItsWitnessesOnly()
    {
        var h = new HandBuiltRefinements();
        var x = new Value(h.Double, "x", HandBuiltModel.Node());
        var y = new Value(h.Double, "y", HandBuiltModel.Node());
        var above = new Value(h.Double, "witness", HandBuiltModel.Node());
        var flag = new Value(h.Bool, "flag", HandBuiltModel.Node());
        var equal = Eq(0, (x, 1), (y, -1));
        var xWitness = Le(0, (x, 1), (above, -1));
        var yWitness = Le(0, (y, 1), (above, -1));

        var alternatives = Booleans.Initializer(flag, equal, positive: false, [Alternative.Empty], [xWitness, yWitness]).ToList();

        Assert.Equal(2, alternatives.Count);
        Assert.Contains(new Alternative([Eq(0, (flag, 1)), equal, xWitness, yWitness]), alternatives);
        Assert.Contains(new Alternative([Eq(-1, (flag, 1))]), alternatives);
    }

    [Fact]
    public void ATrueInequalityFlagCarriesEachNonemptyDenialSeparately()
    {
        var h = new HandBuiltRefinements();
        var x = new Value(h.Int, "x", HandBuiltModel.Node());
        var y = new Value(h.Int, "y", HandBuiltModel.Node());
        var flag = new Value(h.Bool, "flag", HandBuiltModel.Node());
        var equal = Eq(0, (x, 1), (y, -1));
        var below = Le(1, (x, 1), (y, -1));
        var above = Le(1, (y, 1), (x, -1));

        var alternatives = Booleans.Initializer(flag, equal, positive: false, [new Alternative([below]), new Alternative([above])]).ToList();

        Assert.Equal(3, alternatives.Count);
        Assert.Contains(new Alternative([Eq(0, (flag, 1)), equal]), alternatives);
        Assert.Contains(new Alternative([Eq(-1, (flag, 1)), below]), alternatives);
        Assert.Contains(new Alternative([Eq(-1, (flag, 1)), above]), alternatives);
    }
}