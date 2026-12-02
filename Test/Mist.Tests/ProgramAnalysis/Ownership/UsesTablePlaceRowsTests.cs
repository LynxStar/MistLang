using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePlaceRowsTests
{
    private readonly UsesFragments u = new();

    [Fact]
    public void ALocalStandsAsItsPlaceWhenItHoldsAnOwnedValueOrATaskAndAsACopyOtherwise()
    {
        var engine = UsesFragments.Ref(u.Local("e", u.F.Engine));

        Assert.Equal("Places e", u.Stood(engine));
        Assert.Equal("Places t", u.Stood(UsesFragments.Ref(u.Local("t", u.Pending))));
        Assert.Equal("Copy", u.Stood(UsesFragments.Ref(u.Local("n", u.F.Int32))));
        Assert.Empty(u.At(engine));
    }

    [Fact]
    public void ThisStandsAsItsPlaceOnlyInAnOwnedValue()
    {
        Assert.Equal("Places this", u.Stood(new ThisExpression(HandBuiltModel.Node(), u.Gauge)));
        Assert.Equal("Copy", u.Stood(new ThisExpression(HandBuiltModel.Node(), u.F.Counter)));
    }

    [Fact]
    public void AFieldOfThisIsAPlaceAndACopyableOneIsReadWhereItIsReached()
    {
        var owned = new FieldReferenceExpression(HandBuiltModel.Node(), u.Inner);
        var copyable = new FieldReferenceExpression(HandBuiltModel.Node(), u.V);
        var ordinary = new FieldReferenceExpression(HandBuiltModel.Node(), u.F.Count);

        Assert.Equal("Places this.Inner", u.Stood(owned));
        Assert.Empty(u.At(owned));
        Assert.Equal("Copy this.V", u.Stood(copyable));
        Assert.Equal(["this.V:Read"], UsesFragments.Uses(u.At(copyable)));
        Assert.Equal("Copy", u.Stood(ordinary));
        Assert.Empty(u.At(ordinary));
    }

    [Fact]
    public void ABackingFieldIsThePlaceItsPropertyNames()
    {
        var level = new BackingFieldReferenceExpression(HandBuiltModel.Node(), u.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef));
        var core = new BackingFieldReferenceExpression(HandBuiltModel.Node(), u.Property(u.Gauge, "Core", u.F.Engine, ThisTier.ReadonlyRef));

        Assert.Equal("Copy this.Level", u.Stood(level));
        Assert.Equal(["this.Level:Read"], UsesFragments.Uses(u.At(level)));
        Assert.Equal("Places this.Core", u.Stood(core));
        Assert.Empty(u.At(core));
    }

    [Fact]
    public void AFieldReachedThroughAnOwnedValueIsAPlaceUnderIt()
    {
        var inner = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Inner);
        var rpm = OwnedSlotFragments.Access(inner, u.F.Rpm);

        Assert.Equal("Places g.Inner", u.Stood(inner, rpm));
        Assert.Empty(u.At(inner, rpm));
        Assert.Equal("Copy g.Inner.Rpm", u.Stood(rpm));
        Assert.Equal(["g.Inner.Rpm:Read"], UsesFragments.Uses(u.At(rpm)));
    }

    [Fact]
    public void ACopyableFieldIsReadByTheAccessThatYieldsItsValueAndNotByOneThatNamesWhereItIs()
    {
        var stats = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Stats);
        var hits = OwnedSlotFragments.Access(stats, u.Hits);

        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(u.At(stats)));
        Assert.Empty(u.At(stats, hits));
        Assert.Equal(["g.Stats.Hits:Read"], UsesFragments.Uses(u.At(hits)));
    }

    [Fact]
    public void AStaticFieldAndAFieldOfAnOrdinaryValueAreCopiesWithNoPlace()
    {
        var total = new Field("Total", u.F.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = u.Gauge };
        var shared = LendFragments.Static(total);
        var count = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("c", u.F.Counter)), u.F.Count);

        Assert.Equal("Copy", u.Stood(shared));
        Assert.Empty(u.At(shared));
        Assert.Equal("Copy", u.Stood(count));
        Assert.Empty(u.At(count));
    }

    [Fact]
    public void ATupleElementIsThePlaceAtItsPosition()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var p = u.Local("p", pair);
        var first = OwnedSlotFragments.Access(UsesFragments.Ref(p), pair.PositionalFields[0]);
        var second = OwnedSlotFragments.Access(UsesFragments.Ref(p), pair.PositionalFields[1]);

        Assert.Equal("Places p.0", u.Stood(first));
        Assert.Equal("Copy p.1", u.Stood(second));
        Assert.Equal(["p.1:Read"], UsesFragments.Uses(u.At(second)));
    }

    [Fact]
    public void AnElementReadIsThePositionOfADeconstructedValueAndATemporaryOfALoop()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Int32, u.F.Engine);
        var taken = new ElementReadExpression(HandBuiltModel.Node(), u.F.Engine);
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), taken, u.F.Engine, []);
        var deconstruction = new TupleDeconstructionStatement(
            [new LocalVariable("n", u.F.Int32), u.Local("e", u.F.Engine)], UsesFragments.Ref(u.Local("p", pair)), [null, conversion]);
        var item = new ElementReadExpression(HandBuiltModel.Node(), u.F.Engine);
        var loop = new ForEachStatement(
            u.Local("each", u.F.Engine), UsesFragments.Ref(u.Local("all", u.Top)), HandBuiltModel.Block(), new ImplicitConversionExpression(HandBuiltModel.Node(), item, u.F.Engine, []));

        Assert.Equal("Places p.1", u.Stood(taken, deconstruction));
        Assert.Equal("Places p.1", u.Stood(conversion, deconstruction));
        Assert.Equal("Temporary tmp", u.Stood(item, loop));
        Assert.Equal("Copy", u.Stood(new ElementReadExpression(HandBuiltModel.Node(), u.F.Engine)));
        Assert.Empty(u.At(taken, deconstruction));
    }
}