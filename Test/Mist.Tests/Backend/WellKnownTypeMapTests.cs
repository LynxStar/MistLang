using Mist.Backends.CSharpTranspiler.AmbientProvider;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class WellKnownTypeMapTests
{
    [Theory]
    [InlineData("Func")]
    [InlineData("Func`18")]
    [InlineData("Action`0")]
    [InlineData("Action`17")]
    public void NamesOutsideTheDelegateFamiliesAreNotImported(string name)
    {
        Assert.DoesNotContain(("System", name), WellKnownTypeMap.Entries.Keys);
    }
}