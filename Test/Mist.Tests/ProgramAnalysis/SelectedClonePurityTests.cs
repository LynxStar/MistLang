using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SelectedClonePurityTests
{
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";

    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void AnImplicitCloneOfAnExternalObject_ReadsItsCurrentState()
    {
        var findings = soundness.ImplicitCloneOfAnExternalObject();

        Assert.NotEmpty(findings);
        Assert.All(findings, finding => Assert.Contains(finding.Number.Value, new[] { CallsImpure, ReadsMutable }));
    }

    [Fact]
    public void AnImplicitCloneOfAFrozenInputThroughACloneThatReadsOnlyItsSource_IsAdmitted()
    {
        Assert.Empty(soundness.ImplicitCloneOfAFrozenInputThroughACloneReadingOnlyItsSource());
    }
}