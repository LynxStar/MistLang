using Mist.Common.Diagnostics;
using Mist.Driver;
using Tomlyn;
using Tomlyn.Model;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class DiagnosticsPolicyTableTests
{
    private const string Manifest = "/probe/mist.toml";

    [Fact]
    public void AnAbsentTableIsTheDefaultPolicy()
    {
        var bag = new DiagnosticBag();

        var policy = ProjectFileParser.ReadDiagnosticsPolicy(Toml.ToModel("name = \"Probe\""), Manifest, bag);

        Assert.Same(DiagnosticPolicy.Default, policy);
        Assert.Empty(bag.Admitted);
    }

    [Fact]
    public void TheThreeKeysAreRead()
    {
        var optional = ProgramAnalysisDiagnostics.SwitchNotExhaustive.Number.Value;
        var promotable = DriverDiagnostics.GlobalUsingDuplicateNamespace.Number.Value;
        var bag = new DiagnosticBag();

        var policy = ProjectFileParser.ReadDiagnosticsPolicy(
            Toml.ToModel($"[diagnostics]\nwarnings_as_errors = [\"{promotable}\", \"{optional}\"]\ndisable = [\"{optional}\"]\nenable = []"), Manifest, bag);

        Assert.NotNull(policy);
        Assert.Empty(bag.Admitted);
        Assert.False(policy.PromoteAllWarnings);
        Assert.Equal(2, policy.Promoted.Count);
        Assert.Contains(ProgramAnalysisDiagnostics.SwitchNotExhaustive.Number, policy.Disabled);
        Assert.Empty(policy.Enabled);
        Assert.False(policy.IsEnabled(ProgramAnalysisDiagnostics.SwitchNotExhaustive));
    }

    [Fact]
    public void WarningsAsErrorsAcceptsABoolean()
    {
        var policy = ProjectFileParser.ReadDiagnosticsPolicy(Toml.ToModel("[diagnostics]\nwarnings_as_errors = true"), Manifest, new DiagnosticBag());

        Assert.True(policy!.PromoteAllWarnings);
    }

    [Theory]
    [InlineData(null, 3L, "MIST0103")]
    [InlineData("warnings_as_erors", true, "MIST0104")]
    [InlineData("warnings_as_errors", "yes", "MIST0105")]
    [InlineData("disable", "MIST0148", "MIST0105")]
    [InlineData("disable", new object[] { 7L }, "MIST0105")]
    [InlineData("disable", new object[] { "MIST9999" }, "MIST0106")]
    [InlineData("warnings_as_errors", new object[] { "MIST9997" }, "MIST0106")]
    public void AnInvalidEntryProducesOneProjectConfigurationError(string? key, object value, string number)
    {
        var entry = value is object[] items ? (TomlArray)([.. items]) : value;
        var model = new TomlTable { ["diagnostics"] = key is null ? entry : new TomlTable { [key] = entry } };
        var bag = new DiagnosticBag();

        var policy = ProjectFileParser.ReadDiagnosticsPolicy(model, Manifest, bag);

        Assert.Null(policy);
        var occurrence = Assert.Single(bag.Admitted);
        Assert.Equal(number, occurrence.Number.Value);
        Assert.Equal(DiagnosticCategory.Cfg, occurrence.Descriptor.Category);
        Assert.Equal(DiagnosticSeverity.Error, occurrence.Severity);
        Assert.Equal(new ProjectLocation(Manifest, null), occurrence.Location);
    }

    [Fact]
    public void EnableEntriesAreReadIntoTheEnabledSet()
    {
        var optional = ProgramAnalysisDiagnostics.SwitchNotExhaustive;
        var bag = new DiagnosticBag();

        var policy = ProjectFileParser.ReadDiagnosticsPolicy(Toml.ToModel($"[diagnostics]\nenable = [\"{optional.Number.Value}\"]"), Manifest, bag);

        Assert.NotNull(policy);
        Assert.Empty(bag.Admitted);
        Assert.Equal(optional.Number, Assert.Single(policy.Enabled));
        Assert.Empty(policy.Disabled);
        Assert.Empty(policy.Promoted);
    }

    [Theory]
    [InlineData("warnings_as_errors = \"yes\"", "warnings_as_errors", "true, false or an array of diagnostic numbers")]
    [InlineData("enable = true", "enable", "an array of diagnostic numbers")]
    [InlineData("disable = \"MIST0148\"", "disable", "an array of diagnostic numbers")]
    [InlineData("warnings_as_errors = [7]", "warnings_as_errors", "an array of diagnostic numbers written as strings")]
    [InlineData("enable = [true]", "enable", "an array of diagnostic numbers written as strings")]
    public void AWrongShapedValueNamesItsKeyAndTheShapeThatKeyTakes(string entry, string key, string expected)
    {
        var bag = new DiagnosticBag();

        Assert.Null(ProjectFileParser.ReadDiagnosticsPolicy(Toml.ToModel($"[diagnostics]\n{entry}"), Manifest, bag));

        var occurrence = Assert.Single(bag.Admitted);
        Assert.Same(DriverDiagnostics.DiagnosticsValueInvalid, occurrence.Descriptor);
        Assert.Equal($"'{key}' in '[diagnostics]' of '{Manifest}' must be {expected}.", occurrence.Message);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("enable")]
    public void SwitchingAFixedOrPromotableNumberFailsWithOneConfigurationOccurrence(string key)
    {
        var fixedNumber = DriverDiagnostics.ProjectFileNotFound.Number.Value;
        var promotableNumber = DriverDiagnostics.GlobalUsingDuplicateNamespace.Number.Value;
        var bag = new DiagnosticBag();

        var policy = ProjectFileParser.ReadDiagnosticsPolicy(Toml.ToModel($"[diagnostics]\n{key} = [\"{fixedNumber}\", \"{promotableNumber}\"]"), Manifest, bag);

        Assert.Null(policy);
        Assert.Equal(2, bag.Admitted.Count);
        Assert.All(bag.Admitted, occurrence => Assert.Same(DriverDiagnostics.DiagnosticsNumberNotOptional, occurrence.Descriptor));
        Assert.Contains("is a Fixed diagnostic", bag.Admitted[0].Message);
        Assert.Contains("is a Promotable diagnostic", bag.Admitted[1].Message);
    }

    [Fact]
    public void PromotingAnErrorDefaultIsAcceptedAndChangesNothing()
    {
        var bag = new DiagnosticBag();

        var policy = ProjectFileParser.ReadDiagnosticsPolicy(
            Toml.ToModel($"[diagnostics]\nwarnings_as_errors = [\"{DriverDiagnostics.ProjectFileNotFound.Number.Value}\"]"), Manifest, bag);

        Assert.NotNull(policy);
        Assert.Equal((DiagnosticSeverity.Error, null), SeverityPolicy.Apply(DriverDiagnostics.ProjectFileNotFound, policy));
    }
}