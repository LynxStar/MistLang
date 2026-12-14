using Mist.Backends.CSharpTranspiler.AmbientProvider;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AmbientNameArityTests
{
    [Theory]
    [InlineData("Route2", "Route2")]
    [InlineData("Route2`12", "Route2<,,,,,,,,,,,>")]
    public void ClrNameToMistNamePreservesBaseAndEncodesFullArity(string clrName, string expected)
    {
        Assert.Equal(expected, NameFormatTranslator.ClrNameToMistName(clrName));
    }
}