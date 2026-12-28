using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityStorageWriteTests
{
    private const string Writes = "MIST0137";
    private const string FieldAssignedInReadonlyMember = "MIST0251";
    private const string ReadonlyAllocatesMutable = "MIST0260";
    private const string ReadonlyWritesThroughRef = "MIST0261";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void APureTypesSettableAutoPropertyIsWrittenFromOutside()
    {
        Refused(fragments.PureTypeAutoProperty(new PropertyAccessor { IsAuto = true }), Writes, "'X'");
    }

    [Fact]
    public void APureTypesInitOnlyAutoProperty_IsWrittenOnlyWhileConstructed()
    {
        Assert.Empty(fragments.PureTypeAutoProperty(new PropertyAccessor { IsAuto = true, IsInit = true }));
    }

    [Fact]
    public void StructTypedRefReturnTreatedAsAFreshCopy()
    {
        Refused(fragments.StructRefReturnWritten(readonlyMember: false), Writes, "field 'X'");
    }

    [Fact]
    public void StructTypedRefReturnWrittenFromAReadonlyMember()
    {
        Refused(fragments.StructRefReturnWritten(readonlyMember: true), FieldAssignedInReadonlyMember, "'X'");
    }

    [Fact]
    public void ReadonlyMemberWritesItsOwnFieldThroughDeconstruction()
    {
        Refused(fragments.Deconstruction(PurityFragments.DeconstructionSite.ReadonlyField), FieldAssignedInReadonlyMember, "'X'");
    }

    [Fact]
    public void ReadonlyInferenceGrantsConstructorPrivilegeForAnotherInstancesField()
    {
        Refused(fragments.ConstructorPrivilegeOverAnotherInstance(), ReadonlyAllocatesMutable, "'Cell'");
    }

    [Fact]
    public void ReadonlyStructMemberAssigningThis()
    {
        Refused(fragments.StructMemberAssigningThis(PurityFragments.Public with { IsReadonly = true }, new ReadonlyAnalyzer()), ReadonlyWritesThroughRef, "'this'");
    }

    [Fact]
    public void PureStructMemberAssigningThis()
    {
        Refused(fragments.StructMemberAssigningThis(PurityFragments.Pure, new PurityAnalyzer()), Writes, "'this'");
    }

    [Fact]
    public void LocalStructMemberAssigningThis_WritesItsOwnInstance()
    {
        Assert.Empty(fragments.StructMemberAssigningThis(PurityFragments.Local, new PurityAnalyzer()));
    }
}