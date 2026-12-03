using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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

    [Fact]
    public void AWithOverAnAliasOfANonOwnedValueTheOldInferenceCallsALoanReleasesNothingSoTheSourceDropsThePayloadOnce()
    {
        var shapes = new ResultModel();
        var result = shapes.Result(f.Token, shapes.Text);
        var made = new Method("Made", result, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var look = new Method("Look", f.Void, [Owned("value", result, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var source = new LocalVariable("made", result) { InfersOwnership = true };
        var alias = new LocalVariable("alias", result) { InfersOwnership = true };
        var inner = HandBuiltModel.Block(Declare(alias, Ref(source)), With(Ref(alias), HandBuiltModel.Block()));
        var body = HandBuiltModel.Block(Declare(source, f.Call(made)), inner, Run(f.Call(look, Ref(source))));
        string emitted;

        using(LifetimeLowering.Enter(body, tiers: LocalTiers.Declared))
        {
            emitted = Emitted(body);
        }

        Assert.Equal(1, emitted.Split(".Drop()", StringSplitOptions.None).Length - 1);
    }
}