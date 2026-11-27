using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LendSourceDecisionTests
{
    private readonly LendFragments f = new();

    [Theory]
    [InlineData("owned local", ThisTier.Owned)]
    [InlineData("borrowed parameter", ThisTier.Borrowed)]
    [InlineData("frozen parameter", ThisTier.Frozen)]
    [InlineData("owned field of an owned local", ThisTier.Owned)]
    [InlineData("owned field of this", ThisTier.Owned)]
    [InlineData("fresh construction", ThisTier.Owned)]
    [InlineData("call returning owned", ThisTier.Owned)]
    [InlineData("static field of a type that cannot change", ThisTier.Owned)]
    [InlineData("call of a .NET-declared member, refused as unproven", ThisTier.Owned)]
    public void OnlyAnExclusiveHolderLendsBorrowedOrFrozenAccess(string source, ThisTier lends)
    {
        Assert.Equal(lends, LocalOwnership.Empty.Lends(Source(source)));
    }

    [Theory]
    [InlineData("owned", ThisTier.Owned)]
    [InlineData("borrowed", ThisTier.Borrowed)]
    [InlineData("frozen", ThisTier.Frozen)]
    public void AnOwnedFieldIsLentAtItsHoldersOwnTier(string holder, ThisTier lends)
    {
        var parent = Parameter("p", f.Holder, Tier(holder));

        Assert.Equal(lends, LocalOwnership.Empty.Lends(Access(Ref(parent), f.Kept)));
    }

    [Fact]
    public void AnInferredLocalNothingCapturesIsHeldExclusively()
    {
        var s = new LocalVariable("s", f.Box) { InfersOwnership = true };
        var source = Ref(s);
        var body = HandBuiltModel.Block(Declare(s, Fresh(f.Box)), Declare(new LocalVariable("o", f.Box) { Ownership = OwnershipKind.Borrowed }, source));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Lends(source));
    }

    private Expression Source(string source)
    {
        var owned = new LocalVariable("p", f.Holder) { Ownership = OwnershipKind.Owned };
        return source switch
        {
            "owned local" => Ref(new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned }),
            "borrowed parameter" => Ref(Parameter("x", f.Box, Tier("borrowed"))),
            "frozen parameter" => Ref(Parameter("x", f.Box, Tier("frozen"))),
            "owned field of an owned local" => Access(Ref(owned), f.Kept),
            "owned field of this" => Access(new ThisExpression(HandBuiltModel.Node(), f.Holder), f.Kept),
            "fresh construction" => Fresh(f.Box),
            "call returning owned" => Call(new Method("Make", f.Box, [], new MemberModifiers { IsStatic = true }) { ReturnOwnership = OwnershipKind.Owned }),
            "call of a .NET-declared member, refused as unproven" => Call(new Method("Find", f.Box, [], new MemberModifiers { IsStatic = true, IsClrProjected = true })),
            _ => Static(f.Name),
        };
    }
}