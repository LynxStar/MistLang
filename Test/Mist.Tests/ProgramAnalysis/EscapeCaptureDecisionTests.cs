using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EscapeCaptureDecisionTests
{
    [Theory]
    [InlineData(OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void OwnershipAloneIsNoFrameReasonToRefuseACapture(OwnershipKind tier)
    {
        var local = new LocalVariable("held", HandBuiltModel.OwnedClass("Ticket")) { Ownership = tier };

        Assert.Null(EscapeAnalyzer.Why(local, _ => true).Kind);
    }

    [Theory]
    [InlineData(false, "readonly ref")]
    [InlineData(true, null)]
    public void TheFrameRuleRefusesAReadonlyRefCaptureOfAnOrdinaryValue(bool owned, string? kind)
    {
        var type = owned ? HandBuiltModel.OwnedClass("Ticket") : HandBuiltModel.Class("Ticket");
        var local = new LocalVariable("held", type) { IsRef = true, IsReadonly = true };

        Assert.Equal(kind, EscapeAnalyzer.Why(local, _ => owned).Kind);
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, true, "readonly ref")]
    [InlineData(OwnershipKind.Borrowed, true, null)]
    public void TheFrameRuleRefusesAReadonlyRefCaptureOfATupleThatWritesNoLeaseTier(OwnershipKind written, bool isRef, string? kind)
    {
        var pair = new TupleType([HandBuiltModel.OwnedStruct("Plain"), HandBuiltModel.Class("Box")]);
        var local = new LocalVariable("held", pair) { Ownership = written, IsRef = isRef, IsReadonly = written == OwnershipKind.Unrestricted };

        Assert.Equal(kind, EscapeAnalyzer.Why(local, _ => false).Kind);
    }

    [Fact]
    public void OwnershipAloneReportsTheCaptureOfAReadonlyLeaseOfAMutableStruct()
    {
        var local = new LocalVariable("held", HandBuiltModel.OwnedStruct("Plain")) { IsRef = true, IsReadonly = true };

        Assert.Null(EscapeAnalyzer.Why(local, _ => false).Kind);
    }

    [Theory]
    [InlineData(false, "ref struct")]
    [InlineData(true, null)]
    public void TheFrameRuleRefusesARefStructCaptureOfAnOrdinaryValue(bool owned, string? kind)
    {
        var type = new StructType("Cursor", "Probe", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { IsRef = true, IsOwned = owned },
        };
        var local = new LocalVariable("cursor", type);

        Assert.Equal(kind, EscapeAnalyzer.Why(local, _ => owned).Kind);
    }
}