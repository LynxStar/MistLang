using Mist.Common.Diagnostics;
using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class CsprojPropertyKeyValidationTests
{
    private const string Manifest = "/probe/mist.toml";

    [Theory]
    [InlineData("Caf\u00e9", "\u00e9")]
    [InlineData("Prop\u0661", "\u0661")]
    [InlineData("Caf\u00e9@@\u00e9", "@", "\u00e9")]
    [InlineData("Prop\n", "\n")]
    [InlineData("Prop\U0001f600\U0001f600", "\U0001f600")]
    public void InvalidCharacters_AreReportedOnceInSortedOrder(string key, params string[] expectedCharacters)
    {
        var diagnostics = new DiagnosticBag();

        Assert.False(ProjectFileParser.ValidateCsprojPropertyKey(key, Manifest, diagnostics));

        var diagnostic = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0094", diagnostic.Number.Value);
        Assert.Equal(new FileOnly(Manifest), diagnostic.Location);
        Assert.Equal(new NameValue(key), diagnostic.Arguments[0]);
        Assert.Equal(new PathValue(Manifest), diagnostic.Arguments[1]);
        var sequence = Assert.IsType<SequenceValue>(diagnostic.Arguments[2]);
        Assert.Equal(expectedCharacters.Select(character => new NameValue(character)), sequence.Items);
    }

    [Fact]
    public void AsciiLettersDigitsAndAllowedPunctuation_AreAccepted()
    {
        var diagnostics = new DiagnosticBag();

        Assert.True(ProjectFileParser.ValidateCsprojPropertyKey("My.Prop-X_2", Manifest, diagnostics));
        Assert.Empty(diagnostics.Admitted);
    }
}