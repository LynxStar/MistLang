using Mist.Common.Diagnostics;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class DiagnosticPolicyOverridePrecedenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SwitchesOverrideOppositeManifestEntriesWithoutChangingUnrelatedPolicy(bool manifestPromotesAll)
    {
        var enable = DiagnosticNumber.Mint("FIXTURE_ENABLE");
        var disable = DiagnosticNumber.Mint("FIXTURE_DISABLE");
        var keepEnabled = DiagnosticNumber.Mint("FIXTURE_KEEP_ENABLED");
        var keepDisabled = DiagnosticNumber.Mint("FIXTURE_KEEP_DISABLED");
        var newEnabled = DiagnosticNumber.Mint("FIXTURE_NEW_ENABLED");
        var newDisabled = DiagnosticNumber.Mint("FIXTURE_NEW_DISABLED");
        var promoted = DiagnosticNumber.Mint("FIXTURE_PROMOTED");
        var manifest = new DiagnosticPolicy(manifestPromotesAll, manifestPromotesAll ? [] : [promoted],
            Disabled: [enable, keepDisabled], Enabled: [disable, keepEnabled]);
        var overrides = new DiagnosticPolicyOverrides(Enabled: [enable, newEnabled], Disabled: [disable, newDisabled]);

        var result = overrides.Apply(manifest);

        Assert.Equal(["FIXTURE_DISABLE", "FIXTURE_KEEP_DISABLED", "FIXTURE_NEW_DISABLED"],
            result.Disabled.Select(n => n.Value).Order(StringComparer.Ordinal));
        Assert.Equal(["FIXTURE_ENABLE", "FIXTURE_KEEP_ENABLED", "FIXTURE_NEW_ENABLED"],
            result.Enabled.Select(n => n.Value).Order(StringComparer.Ordinal));
        Assert.Equal(manifestPromotesAll, result.PromoteAllWarnings);
        Assert.Equal(manifestPromotesAll ? [] : ["FIXTURE_PROMOTED"], result.Promoted.Select(n => n.Value));
        Assert.Equal("mist.toml", result.PromotionSource);
    }

    [Fact]
    public void PromoteAllReplacesTheManifestList()
    {
        var manifest = new DiagnosticPolicy(false, [DiagnosticNumber.Mint("FIXTURE_MANIFEST_PROMOTED")],
            Disabled: [], Enabled: []);

        var result = new DiagnosticPolicyOverrides(PromoteAll: true).Apply(manifest);

        Assert.True(result.PromoteAllWarnings);
        Assert.Empty(result.Promoted);
        Assert.Equal("command line", result.PromotionSource);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PromotionListReplacesTheManifestPromotionWithoutChangingSwitches(bool manifestPromotesAll)
    {
        var manifestPromoted = DiagnosticNumber.Mint("FIXTURE_MANIFEST_PROMOTED");
        var cliPromoted = DiagnosticNumber.Mint("FIXTURE_CLI_PROMOTED");
        var disabled = DiagnosticNumber.Mint("FIXTURE_DISABLED");
        var enabled = DiagnosticNumber.Mint("FIXTURE_ENABLED");
        var manifest = new DiagnosticPolicy(manifestPromotesAll, manifestPromotesAll ? [] : [manifestPromoted],
            Disabled: [disabled], Enabled: [enabled]);

        var result = new DiagnosticPolicyOverrides(PromoteAll: false, Promoted: [cliPromoted]).Apply(manifest);

        Assert.False(result.PromoteAllWarnings);
        Assert.Equal(cliPromoted, Assert.Single(result.Promoted));
        Assert.Equal(disabled, Assert.Single(result.Disabled));
        Assert.Equal(enabled, Assert.Single(result.Enabled));
        Assert.Equal("command line", result.PromotionSource);
    }
}