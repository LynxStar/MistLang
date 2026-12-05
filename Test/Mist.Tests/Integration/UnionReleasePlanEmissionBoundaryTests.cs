using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Integration;

/// <summary>
/// The boundary between the lifetime plan and emission for a name of a union type: whichever of the two decides a
/// release, the held member's <c>Drop()</c> is written once. Who ends a value is held at Tier 2 by
/// <see cref="ProgramAnalysis.UnionLifetimePlanTests"/>.
/// </summary>
[Trait("Tier", "4")]
public sealed class UnionReleasePlanEmissionBoundaryTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AnOwnerLocalIsReleasedOnceAtItsScopesExit()
    {
        var u = f.Local("u", f.TokenOrText, OwnershipKind.Owned);

        Assert.Equal(["u.Drop();"], Drops(HandBuiltModel.Block(Declare(u, f.New(1))), LocalTiers.Declared));
    }

    [Theory]
    [InlineData(false, "u?.Drop();")]
    [InlineData(true, "b?.Drop();")]
    public void AWithOverAnOwnerReleasesTheValueOnce(bool takes, string released)
    {
        var u = f.Local("u", f.Optional(f.Token), OwnershipKind.Owned);
        var b = f.Local("b", u.Type);
        var scope = With(Ref(u), HandBuiltModel.Block(), b);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, b) ? takes : null);

        Assert.Equal([released], Drops(HandBuiltModel.Block(Declare(u, f.New(1)), scope), tiers));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWithBindingThatTookAFreshValueReleasesEveryMemberWithADropOnce(bool affine)
    {
        IMistType type = affine ? new UnionType([f.Once, f.Text]) : f.Optional(f.Token);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var b = f.Local("b", type);
        var scope = With(f.Call(make), HandBuiltModel.Block(), b);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, b) ? true : null);

        Assert.Equal([affine ? "b.Drop();" : "b?.Drop();"], Drops(HandBuiltModel.Block(scope), tiers));
    }

    private static List<string> Drops(Block body, LocalTiers tiers)
    {
        string emitted;

        using(LifetimeLowering.Enter(body, tiers: tiers))
        {
            emitted = Emitted(body);
        }

        return [.. emitted.Split('\n').Select(line => line.Trim()).Where(line => line.Contains("Drop", StringComparison.Ordinal))];
    }
}