using Mist.Generated;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class UnknownDependentDomainDisplayTests
{
    [Fact]
    public void UnknownIntegerValueDisplaysTheMistDomainKeyword()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);

        Assert.Equal("int", TypeDisplay.Mist(new UnknownValueType(integer)));
        Assert.Equal("unknown", TypeDisplay.Mist(UnknownType.Instance));
    }

    [Fact]
    public void UnknownValueOfNamedRefinementDisplaysTheRefinementName()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var domain = new RefinedType(integer, new AndPatternNode(), "ZeroOrPositiveInt");

        Assert.Equal("ZeroOrPositiveInt", TypeDisplay.Mist(new UnknownValueType(domain)));
    }
}