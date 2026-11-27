using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A root whose tier inference chose is held at that tier: a loan at its own tier, a loan below frozen of an owned value as a
/// copy, a candidate inference refused as no root, and a <c>with</c> binding as owned only where it owns its value.
/// </summary>
[Trait("Tier", "2")]
public sealed class InferredRootTierTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(true, "Frozen")]
    [InlineData(false, "Borrowed")]
    public void AnInferredLeaseOfAFieldIsHeldAtTheTierInferenceChose(bool holderUsedLater, string expected)
    {
        var p = Local("p", f.Rig, infers: true);
        var first = Local("first", f.Engine, infers: true);
        var finish = Static("Finish", f.Void, Parameter("p", f.Rig, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var body = holderUsedLater
            ? HandBuiltModel.Block(Declare(p, New(f.Rig)), Declare(first, Access(Ref(p), f.First)), Run(Call(look, Ref(first))), Run(Call(finish, Ref(p))))
            : HandBuiltModel.Block(Declare(p, New(f.Rig)), HandBuiltModel.Block(Declare(first, Access(Ref(p), f.First)), Run(CallOn(Ref(first), f.Rev))), Run(Call(finish, Ref(p))));

        Assert.Equal(Enum.Parse<RootTier>(expected), RootTiers.Of(first, LocalOwnership.For(body), new ThisTiers()));
    }

    [Fact]
    public void AnInferredViewOfAnOwnedValueIsHeldAsACopy()
    {
        var account = HandBuiltModel.OwnedClass("Account");
        var original = new LocalVariable("original", account) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", account) { InfersOwnership = true };
        var mutate = new Method("Mutate", f.Void, [], default) { DeclaredThisTier = ThisTier.Borrowed };
        var read = new Method("Read", f.Void, [], default) { DeclaredThisTier = ThisTier.ReadonlyRef };
        var body = HandBuiltModel.Block(Declare(original, New(account)), Declare(alias, Ref(original)), Run(CallOn(Ref(original), mutate)), Run(CallOn(Ref(alias), read)));
        var locals = LocalOwnership.For(body);

        Assert.Equal(ThisTier.ReadonlyRef, locals.Of(alias));
        Assert.Equal(RootTier.Copied, RootTiers.Of(alias, locals, new ThisTiers()));
    }

    [Fact]
    public void ACandidateInferenceRefusedHoldsNothing()
    {
        var original = Local("original", f.Engine, OwnershipKind.Owned);
        var alias = Local("alias", f.Engine, infers: true);
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Declare(original, New(f.Engine)),
            HandBuiltModel.Block(Declare(alias, Ref(original)), Run(Call(take, Ref(alias)))), Run(CallOn(Ref(original), f.Rev)));
        var locals = LocalOwnership.For(body);

        Assert.True(locals.Failed(alias));
        Assert.Null(RootTiers.Of(alias, locals, new ThisTiers()));
    }

    [Theory]
    [InlineData("a construction", "Owned")]
    [InlineData("a borrowed parameter", null)]
    public void AWithBindingIsOwnedOnlyWhereItOwnsItsValue(string installed, string? expected)
    {
        var b = Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed));
        var d = Local("d", f.Engine);
        Expression value = installed == "a construction" ? New(f.Engine) : Ref(b);
        var body = HandBuiltModel.Block(new WithBlockStatement(value, HandBuiltModel.Block(Run(CallOn(Ref(d), f.Rev))), d));

        Assert.Equal(expected is null ? null : Enum.Parse<RootTier>(expected), RootTiers.Of(d, LocalOwnership.For(body), new ThisTiers()));
    }
}