using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LeaseWithCleanupTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AWithOverANameTheCheckHoldsAsALeaseReleasesNothingSoTheOwnerDropsTheValueOnce()
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = f.Local("alias");
        var scope = With(Ref(alias), HandBuiltModel.Block());
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), HandBuiltModel.Block(Declare(alias, Ref(original)), scope));
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, alias) ? Holder.Borrowed : null, asked => ReferenceEquals(asked, scope) ? false : null);
        string emitted;

        using(LifetimeLowering.Enter(body, tiers: tiers))
        {
            emitted = Emitted(body);
        }

        Assert.Equal(1, emitted.Split(".Drop()", StringSplitOptions.None).Length - 1);
        Assert.Contains("original.Drop()", emitted, StringComparison.Ordinal);
    }
}