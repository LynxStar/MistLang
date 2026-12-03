using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class LocalTiersPlanTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AReadonlyAliasOfAnOrdinaryTypeIsNoLeaseSoThePlanLeavesItsScopeExitDropToItsDeclaration()
    {
        var held = f.Local("held", f.Shared);
        var alias = new LocalVariable("alias", f.Shared) { IsRef = true, IsReadonly = true };
        var declaration = Declare(alias, Ref(held));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(held, f.New(1, f.Shared)), declaration), tiers: LocalTiers.Declared);

        Assert.False(plan.Covers(declaration));
    }

    [Theory]
    [InlineData("Owner", "AtExit", "None")]
    [InlineData("Borrowed", "None", "AtExit")]
    public void ANameDeclaredFromAnOwnerEndsTheValueOnlyWhereTheCheckMadeItTheOwner(string inferred, string alias, string original)
    {
        var source = f.Local("original", ownership: OwnershipKind.Owned);
        var declared = f.Local("alias");
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), HandBuiltModel.Block(Declare(declared, Ref(source))));
        var plan = LocalLifetimes.Plan(body, tiers: new LocalTiers(asked => ReferenceEquals(asked, declared) ? Enum.Parse<Holder>(inferred) : null, _ => null));

        Assert.Equal(Enum.Parse<LifetimeRelease>(alias), plan.ReleaseOf(declared));
        Assert.Equal(Enum.Parse<LifetimeRelease>(original), plan.ReleaseOf(source));
    }

    [Theory]
    [InlineData(true, "AtExit")]
    [InlineData(false, "None")]
    public void AWithBindingEndsItsValueOnlyWhereItsScopeTookIt(bool takes, string release)
    {
        var binding = f.Local("installed");
        var scope = With(f.Call(f.Make), HandBuiltModel.Block(), binding);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, binding) ? takes : null);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(scope), tiers: tiers);

        Assert.Equal(Enum.Parse<LifetimeRelease>(release), plan.ReleaseOf(binding));
    }
}