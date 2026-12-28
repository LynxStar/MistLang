using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ProjectedStoragePurityTests
{
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";
    private const string CallsMutable = "MIST0257";

    private readonly PurityFragments fragments = new();
    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void NewtypeCopyConversionJudgesMutableStorage()
    {
        Refused(fragments.NewtypeCopyConversionReadsMutableStorage(), ReadsMutable, "a copy of 'r'");
    }

    [Fact]
    public void IndexFromEndJudgesCountGetter()
    {
        Refused(fragments.IndexFromEndRunsCountGetterUnjudged(), CallsImpure, "'Count'");
    }

    [Fact]
    public void ListPatternJudgesCountAndIndexerGetters()
    {
        Refused(fragments.ListPatternRunsCountAndIndexerGettersUnjudged(), CallsImpure, "'Count'");
    }

    [Fact]
    public void AStructsLocalReadonlyMember_MayNotReadThroughAnOwnedReferenceFieldOfTheCopy()
    {
        var finding = Assert.Single(soundness.StructLocalReadonlyMemberReadsThroughAnOwnedFieldOfACopy());

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains("'Look'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PureMethodCallsAnUnmarkedStructMemberWritingThroughAnOwnedField()
    {
        var finding = Assert.Single(soundness.CallsAnUnmarkedStructMemberWritingThroughAnOwnedField(new PurityAnalyzer(), PuritySoundnessFragments.PureStatic));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("Bump", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadonlyMethodCallsAnUnmarkedStructMemberWritingThroughAnOwnedField()
    {
        var finding = Assert.Single(soundness.CallsAnUnmarkedStructMemberWritingThroughAnOwnedField(new ReadonlyAnalyzer(), PuritySoundnessFragments.ReadonlyStatic));

        Assert.Equal(CallsMutable, finding.Number.Value);
        Assert.Contains("Bump", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StructLocalMemberWritesTheCopysOwnValueField()
    {
        Assert.Empty(soundness.Judge(new PurityAnalyzer(), soundness.CountingCell().Bump));
    }

    [Fact]
    public void StructLocalReadonlyMemberReadsTheCopysOwnValueField()
    {
        Assert.Empty(soundness.Judge(new PurityAnalyzer(), soundness.CountingCell().Look));
    }

    [Fact]
    public void PureMethodCallsAStructsLocalMembersOnAParameter()
    {
        Assert.Empty(soundness.PureMethodCallsAStructsLocalMembersOnAParameter());
    }

    [Fact]
    public void AReadonlyTypesSettablePropertyStorage_IsNotStable()
    {
        var finding = Assert.Single(soundness.ReadonlyTypeFieldBackedSettablePropertyReadThroughAnUnrestrictedReference());

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("'Peek'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadonlyTypeSettablePropertyReadThroughAFrozenReference()
    {
        Assert.Empty(soundness.ReadonlyTypePropertyRead(new PropertyAccessor { IsAuto = true }, OwnershipKind.Frozen));
    }

    [Fact]
    public void ReadonlyTypeInitOnlyPropertyReadThroughAnUnrestrictedReference()
    {
        Assert.Empty(soundness.ReadonlyTypePropertyRead(new PropertyAccessor { IsAuto = true, IsInit = true }, OwnershipKind.Unrestricted));
    }

    [Fact]
    public void APureMethod_MayIterateItsOwnParamsArray()
    {
        Assert.Empty(soundness.PureMethodIteratesAnArrayParameter(flattened: true));
    }

    [Fact]
    public void APureMethod_StillMayNotIterateAnOrdinaryArrayParameter()
    {
        var finding = Assert.Single(soundness.PureMethodIteratesAnArrayParameter(flattened: false));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains("'Sum'", finding.Message, StringComparison.Ordinal);
    }
}