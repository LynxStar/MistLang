using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A move the ownership flow refuses moves nothing, whatever refused it, so the lender's later use is not reported a second
/// time as a use after a move (one mistake, one report).
/// </summary>
[Trait("Tier", "2")]
public sealed class RefusedMoveTests
{
    private readonly FieldLeaseFragments g = new();

    [Theory]
    [InlineData("a frozen lease of it", "MIST0229")]
    [InlineData("a borrowed lease of it", "MIST0229")]
    [InlineData("a field of it lent frozen", "MIST0234")]
    [InlineData("the receiver of the same call", "MIST0229")]
    [InlineData("a readonly ref view of it", "MIST0229")]
    [InlineData("an installation of it", "MIST0479")]
    public void AMoveRefusedForWhatHoldsTheLenderLeavesItUsable(string holding, string refusal)
    {
        var view = new LocalVariable("r", g.F.Engine) { IsRef = true, IsReadonly = true };
        var e = Local("e", g.F.Engine, OwnershipKind.Owned);
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var lease = Local("l", g.F.Engine, holding == "a borrowed lease of it" ? OwnershipKind.Borrowed : OwnershipKind.Frozen);
        var mix = g.F.Method(g.F.Engine, "Mix", ThisTier.Borrowed, Parameter("o", g.F.Engine, OwnershipKind.Owned));
        Statement[] body = holding switch
        {
            "a field of it lent frozen" =>
                [Declare(c, New(g.Car)), Declare(lease, Access(Ref(c), g.Spare)), Run(Pass(g.Give, Ref(c, 37))), Run(Pass(g.Look, Ref(lease))), Run(Pass(g.Look, Access(Ref(c), g.Spare)))],
            "the receiver of the same call" => [Declare(e, New(g.F.Engine)), Run(CallOn(Ref(e), mix, 0, Ref(e, 37))), Run(Pass(g.Look, Ref(e)))],
            "a readonly ref view of it" => [Declare(e, New(g.F.Engine)), Declare(view, Ref(e)), Run(Pass(g.Keep, Ref(e, 37))), Run(Pass(g.Look, Ref(view))), Run(Pass(g.Look, Ref(e)))],
            "an installation of it" => [Declare(e, New(g.F.Engine)), new WithBlockStatement(Ref(e), HandBuiltModel.Block(Run(Pass(g.Keep, Ref(e, 37))), Run(Pass(g.Look, Ref(e)))))],
            _ => [Declare(e, New(g.F.Engine)), Declare(lease, Ref(e)), Run(Pass(g.Keep, Ref(e, 37))), Run(Pass(g.Look, Ref(lease))), Run(Pass(g.Look, Ref(e)))],
        };
        using var entered = g.Entered();

        var found = g.Diagnose(HandBuiltModel.Block(body), null);
        Assert.Equal(refusal, Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "MIST0264")]
    [InlineData(OwnershipKind.Frozen, "MIST0264")]
    [InlineData(OwnershipKind.Owned, null)]
    public void ADeclaredLeaseMovedIntoAnOwnedDestinationIsRefusedOnce(OwnershipKind tier, string? expected)
    {
        var t = Local("t", g.F.Ticket, OwnershipKind.Owned);
        var b = Local("b", g.F.Ticket, tier);
        var burn = Static("Burn", g.F.Void, Tiered("t", g.F.Ticket, OwnershipKind.Owned));
        Statement[] body = tier == OwnershipKind.Owned
            ? [Declare(b, New(g.F.Ticket)), Run(Pass(burn, Ref(b, 37)))]
            : [Declare(t, New(g.F.Ticket)), Declare(b, Ref(t)), Run(Pass(burn, Ref(b, 37)))];
        using var entered = g.Entered();

        var found = g.Diagnose(HandBuiltModel.Block(body), null);
        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void AnAdmittedMoveStillLeavesTheLenderMoved()
    {
        var e = Local("e", g.F.Engine, OwnershipKind.Owned);
        using var entered = g.Entered();

        var found = g.Diagnose(HandBuiltModel.Block(Declare(e, New(g.F.Engine)), Run(Pass(g.Keep, Ref(e))), Run(Pass(g.Look, Ref(e, 37)))), null);
        Assert.Equal("MIST0227", Assert.Single(found).Number.Value);
    }
}