using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class IdentifierSpellingTests
{
    [Theory]
    [InlineData("fixed")]
    [InlineData("lock")]
    [InlineData("checked")]
    [InlineData("goto")]
    [InlineData("event")]
    [InlineData("unsafe")]
    [InlineData("delegate")]
    public void AReservedCSharpKeywordIsWrittenVerbatim(string name)
    {
        Assert.Equal("@" + name, IdentifierSpelling.Of(name));
    }

    [Theory]
    [InlineData("file")]
    [InlineData("partial")]
    [InlineData("record")]
    [InlineData("required")]
    [InlineData("scoped")]
    public void AContextualKeywordCSharpRefusesAsATypeNameIsWrittenVerbatim(string name)
    {
        Assert.Equal("@" + name, IdentifierSpelling.Of(name));
    }

    [Theory]
    [InlineData("var")]
    [InlineData("value")]
    [InlineData("nameof")]
    [InlineData("fixedValue")]
    [InlineData("Fixed")]
    public void AContextualKeywordOrOrdinaryNameIsWrittenAsItIs(string name)
    {
        Assert.Equal(name, IdentifierSpelling.Of(name));
    }

    [Theory]
    [InlineData("HelloMist.unsafe", "HelloMist.@unsafe")]
    [InlineData("event.Inner", "@event.Inner")]
    [InlineData("HelloMist", "HelloMist")]
    [InlineData("My-App", "My_App")]
    [InlineData("R13.data-access.event", "R13.data_access.@event")]
    public void ADottedNameIsSpelledSegmentBySegment(string name, string expected)
    {
        Assert.Equal(expected, IdentifierSpelling.Qualified(name));
    }

    [Theory]
    [InlineData("App.2024", "App._2024")]
    [InlineData("App.with space", "App.with_space")]
    [InlineData("App..x", "App._.x")]
    [InlineData("App.event", "App.event")]
    [InlineData("App.data_access", "App.data_access")]
    [InlineData("", "")]
    public void ANamespaceSegmentThatIsNotAnIdentifierTakesUnderscores(string name, string expected)
    {
        Assert.Equal(expected, IdentifierSpelling.Namespace(name));
    }
}