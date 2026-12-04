using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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

        Assert.Null(EscapeAnalyzer.Why(local).Kind);
    }
}