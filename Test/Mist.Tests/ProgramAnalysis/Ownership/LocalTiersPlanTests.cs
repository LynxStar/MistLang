using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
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

    [Theory]
    [InlineData(true, "None", "AtExit")]
    [InlineData(false, "AtExit", "None")]
    public void AnAliasOfATrackedTypeThatIsNoOwnedValueOwnsItsValueOnlyWhereTheOldInferenceCallsItNoLoan(bool usedAfter, string alias, string original)
    {
        var (made, look, result) = Carrier();
        var source = new LocalVariable("made", result) { InfersOwnership = true };
        var declared = new LocalVariable("alias", result) { InfersOwnership = true };
        Statement[] after = usedAfter ? [Run(f.Call(look, Ref(source)))] : [];
        var body = HandBuiltModel.Block([Declare(source, f.Call(made)), HandBuiltModel.Block(Declare(declared, Ref(source)), Run(f.Call(look, Ref(declared)))), .. after]);
        var plan = LocalLifetimes.Plan(body, tiers: LocalTiers.Declared);

        Assert.Equal(usedAfter, LocalOwnership.For(body).IsLoan(declared));
        Assert.Equal(Enum.Parse<LifetimeRelease>(alias), plan.ReleaseOf(declared));
        Assert.Equal(Enum.Parse<LifetimeRelease>(original), plan.ReleaseOf(source));
    }

    [Fact]
    public void AWithOverAnAliasTheOldInferenceCallsALoanEndsNothing()
    {
        var (made, look, result) = Carrier();
        var source = new LocalVariable("made", result) { InfersOwnership = true };
        var declared = new LocalVariable("alias", result) { InfersOwnership = true };
        var binding = f.Local("installed", result);
        var inner = HandBuiltModel.Block(Declare(declared, Ref(source)), With(Ref(declared), HandBuiltModel.Block(), binding));
        var body = HandBuiltModel.Block(Declare(source, f.Call(made)), inner, Run(f.Call(look, Ref(source))));
        var plan = LocalLifetimes.Plan(body, tiers: LocalTiers.Declared);

        Assert.True(LocalOwnership.For(body).IsLoan(declared));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(source));
    }

    private (Method Made, Method Look, IMistType Result) Carrier()
    {
        var shapes = new ResultModel();
        var result = shapes.Result(f.Token, shapes.Text);
        var made = new Method("Made", result, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var look = new Method("Look", f.Void, [Owned("value", result, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return (made, look, result);
    }
}