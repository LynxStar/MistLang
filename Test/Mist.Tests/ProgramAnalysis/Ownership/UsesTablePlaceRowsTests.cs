using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    public void AStaticFieldOfAnOwnedTypeNamedBareIsACopyWithNoPlace()
    {
        var isStatic = new MemberModifiers { IsStatic = true };
        var total = new FieldReferenceExpression(HandBuiltModel.Node(), new Field("Total", u.F.Int32, OwnershipKind.Unrestricted, isStatic) { DeclaringType = u.Gauge });
        var made = new BackingFieldReferenceExpression(HandBuiltModel.Node(), new Property("Made", u.F.Int32, isStatic) { DeclaringType = u.Gauge });

        Assert.Equal("Copy", u.Stood(total));
        Assert.Empty(u.At(total));
        Assert.Equal("Copy", u.Stood(made));
        Assert.Empty(u.At(made));
    }

    [Fact]
    public void AStructFieldAMemberRunsOnIsNotReadAtItsOwnStepAndACopyableIndexIs()
    {
        MemberAccessExpression stats()
        {
            return OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Stats);
        }

        var indexed = new IndexExpression(HandBuiltModel.Node(), stats(), HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32) { Indexer = u.Indexer(u.Meter, ThisTier.ReadonlyRef) };
        var worn = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), stats(), u.Property(u.Meter, "Worn", u.F.Int32, ThisTier.Borrowed), "MeterExtensions", u.F.Int32);
        var position = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("h", u.Gauge)), u.V);
        var keyed = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("k", u.Gauge)), position, u.F.Int32) { Indexer = u.Indexer(u.Gauge, ThisTier.Borrowed) };

        Assert.Empty(u.At(indexed.Receiver, indexed));
        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(u.At(indexed)));
        Assert.Empty(u.At(worn.Receiver, worn));
        Assert.Equal(["g.Stats:Write"], UsesFragments.Uses(u.At(worn)));
        Assert.Equal(["h.V:Read"], UsesFragments.Uses(u.At(position, keyed)));
        Assert.Equal(["k:Borrow"], UsesFragments.Uses(u.At(keyed)));
    }

    [Fact]
    public void ACopyableFieldARefLocalNamesIsNotReadAtItsOwnStep()
    {
        var field = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), u.V);
        var alias = LendFragments.Declare(new LocalVariable("r", u.F.Int32) { IsRef = true, IsReadonly = true }, field);
        var copied = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("h", u.Gauge)), u.V);

        Assert.Empty(u.At(field, alias));
        Assert.Equal(["h.V:Read"], UsesFragments.Uses(u.At(copied, LendFragments.Declare(new LocalVariable("n", u.F.Int32), copied))));
    }

    [Fact]
    public void AnElementProjectedOutOfASpreadIsOnePlaceWhicheverAccessNamesIt()
    {
        var items = OwnedSlotFragments.Hold(u.Gauge, "Items", u.Top);
        var g = u.Local("g", u.Gauge);
        MemberAccessExpression element(int index, IMistType type)
        {
            var projected = new Field($"Items{index + 1}", type, items.Ownership, items.Modifiers) { StorageSource = items, StorageElementIndex = index };

            return new MemberAccessExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), projected.Name, type, member: new FieldResult(projected, u.Gauge, []));
        }

        Assert.Equal("Places g.Items.0", u.Stood(element(0, u.F.Engine)));
        Assert.Equal(Assert.Single(u.Operand(element(0, u.F.Engine)).Places), Assert.Single(u.Operand(element(0, u.F.Engine)).Places));
        Assert.Equal("Copy g.Items.1", u.Stood(element(1, u.F.Int32)));
    }

    [Fact]
    public void AProjectedElementNamedBareInsideItsTypeIsThePlaceTheMemberAccessNames()
    {
        var items = OwnedSlotFragments.Hold(u.Gauge, "Items", u.Top);
        Field element()
        {
            return new Field("Items1", u.F.Engine, items.Ownership, items.Modifiers) { StorageSource = items, StorageElementIndex = 0 };
        }

        var bare = new FieldReferenceExpression(HandBuiltModel.Node(), element());
        var written = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), u.Gauge), "Items1", u.F.Engine, member: new FieldResult(element(), u.Gauge, []));
        var take = UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking("owned", u.F.Engine)), null, bare);

        Assert.Equal("Places this.Items.0", u.Stood(bare, take));
        Assert.Equal(Assert.Single(u.Operand(written).Places), Assert.Single(u.Operand(bare, take).Places));
        Assert.Equal(["this.Items.0:Move"], UsesFragments.Uses(u.At(take)));
        Assert.Equal(Holder.Borrowed, Assert.Single(u.Walk(take)).Holder);
    }

    [Fact]
    public void AnElementOfACopyableTupleFieldIsReadAtItsOwnPlaceAndTheTupleIsNotReadOnTheWay()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Int32, u.F.Int32);
        var inner = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), OwnedSlotFragments.Hold(u.Gauge, "Pair", pair));
        var first = OwnedSlotFragments.Access(inner, pair.PositionalFields[0]);

        Assert.Equal("Copy g.Pair.0", u.Stood(first));
        Assert.Empty(u.At(inner, first));
        Assert.Equal(["g.Pair.0:Read"], UsesFragments.Uses(u.At(first)));
    }

    [Fact]
    public void ACopyableFieldThatIsNoStructIsReadAtItsOwnStepWhenItIsIndexed()
    {
        var label = OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Label);
        var letter = new IndexExpression(HandBuiltModel.Node(), label, HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32) { Indexer = u.Indexer(u.Text, ThisTier.None) };

        Assert.Equal(["g.Label:Read"], UsesFragments.Uses(u.At(label, letter)));
        Assert.Empty(UsesFragments.Uses(u.At(letter)));
        Assert.Empty(UsesFragments.Refused(u.At(letter)));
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