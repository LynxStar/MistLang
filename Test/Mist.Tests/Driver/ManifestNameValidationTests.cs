using Mist.Common.Diagnostics;
using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class ManifestNameValidationTests
{
    [Theory]
    [InlineData("A-b_c.D0")]
    [InlineData(".-_..")]
    [InlineData("App\n")]
    public void NamesInTheManifestAlphabetAreAccepted(string name)
    {
        Assert.Null(ProjectFileParser.ManifestNameRejection(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Caf\u00e9", "\u00e9")]
    [InlineData("Caf\u00e9@@\u00e9#/!\u0661\U0001f600\U0001f600", "!", "#", "/", "@", "\u00e9", "\u0661", "\U0001f600")]
    [InlineData("\n", "\n")]
    [InlineData("App\n\n", "\n")]
    [InlineData("App\nName", "\n")]
    [InlineData("App\r\n", "\n", "\r")]
    [InlineData("Bad Name\n", "\n", " ")]
    public void RejectedNamesIncludeTheirDistinctInvalidCharacters(string name, params string[] expected)
    {
        var rejection = ProjectFileParser.ManifestNameRejection(name);

        Assert.NotNull(rejection);
        Assert.Equal(expected.Select(character => new NameValue(character)), rejection.Items);
    }
}