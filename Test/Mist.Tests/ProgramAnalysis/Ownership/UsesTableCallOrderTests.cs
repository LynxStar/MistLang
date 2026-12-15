using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableCallOrderTests
{
    private readonly UsesFragments u = new();

    [Fact]
    public void AnOperandNamedBeforeAnInnerCallRunsIsUsedWhenTheCallThatTakesItDoes()
    {
        var a = u.Local("a", u.F.Engine);
        var inner = UsesFragments.Call(u.Static("G", u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine)), null, UsesFragments.Ref(a));
        var outer = UsesFragments.Call(u.Static("F", u.F.Int32, UsesFragments.Taking("owned", u.F.Engine), new Parameter("n", u.F.Int32)), null, UsesFragments.Ref(a), inner);

        Assert.Empty(u.Walk(outer));
    }

    [Fact]
    public void AnInnerCallThatMovesAnOperandRunsBeforeTheCallThatUsesItAgain()
    {
        var a = u.Local("a", u.F.Engine);
        var again = UsesFragments.Ref(a);
        var inner = UsesFragments.Call(u.Static("G", u.F.Int32, UsesFragments.Taking("owned", u.F.Engine)), null, UsesFragments.Ref(a));
        var outer = UsesFragments.Call(u.Static("F", u.F.Int32, new Parameter("n", u.F.Int32), UsesFragments.Taking("frozen", u.F.Engine)), null, inner, again);

        var refused = Assert.Single(u.Walk(outer));

        Assert.Same(again, refused.Use.At);
        Assert.Equal(new Place(a), refused.Moved);
    }

    [Fact]
    public void ACloneCallRunsBeforeItsTakerAndItsLiveViewHasEndedWhenTheTakersUsesAreJudged()
    {
        var b = u.Local("b", u.F.Engine, Holder.Borrowed);
        var mix = u.Static("Mix", u.F.Int32, UsesFragments.Taking("owned", u.F.Engine), UsesFragments.Taking("borrowed", u.F.Engine));
        var taker = UsesFragments.Call(mix, null, new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(b)), UsesFragments.Ref(b));

        Assert.Equal([["b:LiveView"], ["tmp:Move", "b:Borrow"]], u.At(taker).Select(UsesFragments.Uses));
        Assert.Empty(u.Walk(taker));
    }

    [Fact]
    public void TwoOperandsOfOneCallThatRefuseEachOtherAreRefusedAtTheLaterOne()
    {
        var a = u.Local("a", u.F.Engine);
        var first = UsesFragments.Ref(a);
        var second = UsesFragments.Ref(a);
        var both = u.Static("Both", u.F.Int32, UsesFragments.Taking("borrowed", u.F.Engine), UsesFragments.Taking("borrowed", u.F.Engine));
        var looks = u.Static("Looks", u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine), UsesFragments.Taking("frozen", u.F.Engine));

        var refused = Assert.Single(u.Walk(UsesFragments.Call(both, null, first, second)));

        Assert.Same(second, refused.Use.At);
        Assert.Same(first, refused.Beside?.At);
        Assert.Empty(u.Walk(UsesFragments.Call(looks, null, UsesFragments.Ref(a), UsesFragments.Ref(a))));
    }

    [Fact]
    public void AReceiverAndAnArgumentThatIsItsFieldRefuseEachOther()
    {
        var g = u.Local("g", u.Gauge);
        var inner = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner);
        var absorb = u.Method(u.Gauge, "Absorb", u.F.Int32, ThisTier.Borrowed, default, UsesFragments.Taking("frozen", u.F.Engine));

        var refused = Assert.Single(u.Walk(UsesFragments.Call(absorb, UsesFragments.Ref(g), inner)));

        Assert.Same(inner, refused.Use.At);
        Assert.Equal(UseRole.Receiver, refused.Beside?.Role);
    }

    [Fact]
    public void ATemporaryStartsLiveWhereItIsMadeAndIsMovedByTheCallThatTakesIt()
    {
        var make = UsesFragments.Call(u.Static("Make", u.F.Engine), null);
        var take = UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking("owned", u.F.Engine)), null, make);

        Assert.Equal(["tmp:Move"], UsesFragments.Uses(u.At(take)));
        Assert.Empty(u.Walk(take));
    }

    [Fact]
    public void TheConstructionCallRunsBeforeTheEntriesOfItsInitializer()
    {
        var e = u.Local("e", u.F.Engine);
        var again = UsesFragments.Ref(e);
        var constructor = new Constructor("Gauge", u.Gauge, [UsesFragments.Taking("owned", u.F.Engine)], default) { DeclaringType = u.Gauge };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Inner", again, u.F.Engine, member: new FieldResult(u.Inner, u.Gauge, []));

        var refused = Assert.Single(u.Walk(UsesFragments.New(u.Gauge, constructor, [UsesFragments.Ref(e)], entry)));

        Assert.Same(again, refused.Use.At);
        Assert.Equal(new Place(e), refused.Moved);
    }
}