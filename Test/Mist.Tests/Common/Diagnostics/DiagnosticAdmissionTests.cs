using System.Reflection;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class DiagnosticAdmissionTests
{
    [Fact]
    public void PolicyDecisionsComeFromTheSelectedAssemblyOnly()
    {
        var target = typeof(DiagnosticAdmissionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var core = typeof(DiagnosticPolicy).Assembly;

        foreach(var helper in new[] { typeof(AdmissionSettings), typeof(DiagnosticAdmission), typeof(AdmissionSeverity) })
        {
            Assert.Equal(target, helper.Assembly.GetName().Name);
            if(core != helper.Assembly)
            {
                Assert.Null(core.GetType(helper.FullName!));
            }
        }
    }

    [Theory]
    [InlineData(null, false, true, true, "workspace")]
    [InlineData(null, true, true, false, "command line")]
    [InlineData(false, false, false, false, "command line")]
    public void OmittedAndEmptyListsHaveDistinctPrecedenceWithoutMutatingTheManifest(
        bool? all, bool emptyList, bool expectedAll, bool inheritList, string source)
    {
        var number = DiagnosticNumber.Mint("FIXTURE_PRIOR");
        var manifest = new DiagnosticPolicy(true, [number], [], []) { PromotionSource = "workspace" };
        var overrides = new DiagnosticPolicyOverrides(all, emptyList ? [] : null);

        var merged = overrides.Apply(manifest);

        Assert.NotSame(manifest, merged);
        Assert.Equal(expectedAll, merged.PromoteAllWarnings);
        Assert.Equal(source, merged.PromotionSource);
        if(inheritList)
        {
            Assert.Same(manifest.Promoted, merged.Promoted);
        }
        else
        {
            Assert.Empty(merged.Promoted);
        }

        Assert.True(manifest.PromoteAllWarnings);
        Assert.Equal(number, Assert.Single(manifest.Promoted));
        Assert.Equal("workspace", manifest.PromotionSource);
    }

    [Fact]
    public void OpposingSwitchesCancelBothEntriesAndLeaveTheirInputsIntact()
    {
        var number = DiagnosticNumber.Mint("FIXTURE_CONFLICT");
        var manifest = new DiagnosticPolicy(false, [], [number], [number]);
        var overrides = new DiagnosticPolicyOverrides(Disabled: [number], Enabled: [number]);

        var merged = overrides.Apply(manifest);

        Assert.Empty(merged.Disabled);
        Assert.Empty(merged.Enabled);
        Assert.Equal(number, Assert.Single(manifest.Disabled));
        Assert.Equal(number, Assert.Single(manifest.Enabled));
        Assert.Equal(number, Assert.Single(overrides.Disabled!));
        Assert.Equal(number, Assert.Single(overrides.Enabled!));
    }

    [Fact]
    public void DefaultOnUsesOnlyTheDisableSetWhenBothContainTheNumber()
    {
        var rule = DiagnosticFixtures.Descriptor("FIXTURE_SWITCH", "probe", DiagnosticSeverity.Warning, policy: PolicyClass.Optional);
        var policy = new DiagnosticPolicy(false, [], [rule.Number], [rule.Number]);

        Assert.False(policy.IsEnabled(rule));
    }

    [Theory]
    [InlineData(DiagnosticSeverity.Info, true, "promoted to an error by warnings_as_errors naming FIXTURE_REASON in workspace")]
    [InlineData(DiagnosticSeverity.Warning, false, "promoted to an error by warnings_as_errors = true in workspace")]
    [InlineData(DiagnosticSeverity.Error, true, null)]
    public void NamedReasonWinsOverBlanketUnlessAlreadyAnError(DiagnosticSeverity severity, bool listed, string? expected)
    {
        var rule = DiagnosticFixtures.Descriptor("FIXTURE_REASON", "probe", severity, policy: PolicyClass.Promotable);
        var policy = new DiagnosticPolicy(true, listed ? [rule.Number] : [], [], []) { PromotionSource = "workspace" };

        Assert.Equal((DiagnosticSeverity.Error, expected), SeverityPolicy.Apply(rule, policy));
    }
}