using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePlaceDecisionTests
{
    private readonly UsesFragments u = new();
    private readonly LocalVariable g;

    public UsesTablePlaceDecisionTests()
    {
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void AFieldOfACopyableClassHeldInAFieldIsNoPlaceAndTheReferenceIsReadWhereItIsReached()
    {
        var peer = OwnedSlotFragments.Access(UsesFragments.Ref(g), OwnedSlotFragments.Hold(u.Gauge, "Peer", u.F.Counter));
        var count = OwnedSlotFragments.Access(peer, u.F.Count);

        Assert.Equal("Copy g.Peer", u.Stood(peer, count));
        Assert.Equal(["g.Peer:Read"], UsesFragments.Uses(u.At(peer, count)));
        Assert.Equal("Copy", u.Stood(count));
        Assert.Empty(u.At(count));
    }

    [Fact]
    public void AFieldReachedThroughAnOptionalOrAliasedStructOrTupleFieldIsAPlaceUnderItsOwner()
    {
        var none = u.F.Model.Type("Void");
        var pair = OwnedSlotFragments.Tuple(u.F.Int32, u.F.Int32);
        var reading = new TypeAlias("Reading", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = u.Meter };
        MemberAccessExpression reached(string name, IMistType type, Field field)
        {
            var holder = OwnedSlotFragments.Access(UsesFragments.Ref(g), OwnedSlotFragments.Hold(u.Gauge, name, type));

            return new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, field.Type, isConditional: type is UnionType, member: new FieldResult(field, type, []));
        }

        var spare = reached("Spare", u.F.Model.Interner.GetOrCreateUnionType([u.Meter, none]), u.Hits);
        var maybe = reached("Maybe", u.F.Model.Interner.GetOrCreateUnionType([pair, none]), pair.PositionalFields[1]);
        var named = reached("Named", reading, u.Hits);

        foreach(var (access, place) in new[] { (spare, "g.Spare.Hits"), (maybe, "g.Maybe.1"), (named, "g.Named.Hits") })
        {
            Assert.Equal($"Copy {place}", u.Stood(access));
            Assert.Empty(u.At(access.Receiver, access));
            Assert.Equal([$"{place}:Read"], UsesFragments.Uses(u.At(access)));
        }
    }

    [Fact]
    public void AFieldOfAnOperandThatMayBeSeveralPlacesIsThatFieldOfEachOfThem()
    {
        var x = u.Local("x", u.F.Model.Interner.GetOrCreateUnionType([u.Gauge, u.F.Model.Type("Void")]));
        var y = u.Local("y", u.Gauge);
        MemberAccessExpression of(Field field)
        {
            return OwnedSlotFragments.Access(StoreFragments.Coalesce(UsesFragments.Ref(x), UsesFragments.Ref(y)), field);
        }

        var inner = of(u.Inner);
        var look = UsesFragments.Call(u.Static("Look", u.F.Int32, UsesFragments.Taking("frozen", u.F.Engine)), null, inner);
        var value = of(u.V);

        Assert.Equal("Places x.Inner y.Inner", u.Stood(inner, look));
        Assert.Equal(["x.Inner:Freeze", "y.Inner:Freeze"], UsesFragments.Uses(u.At(look)));
        Assert.Equal("Copy x.V y.V", u.Stood(value));
        Assert.Equal(["x.V:Read", "y.V:Read"], UsesFragments.Uses(u.At(value)));
    }
}