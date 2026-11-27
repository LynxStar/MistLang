using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ThisPlaceTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AnInstanceBodyOfAnOwnedTypeHasOneSelf()
    {
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed);
        var tiers = new ThisTiers();

        var self = ThisPlaces.Root(member, member.Body!, tiers);

        Assert.NotNull(self);
        Assert.Equal("this", self.Name);
        Assert.Same(self, ThisPlaces.Root(member, member.Body!, tiers));
        Assert.NotSame(self, ThisPlaces.Root(member, HandBuiltModel.Block(), tiers));
    }

    [Theory]
    [InlineData("static member")]
    [InlineData("ordinary type")]
    [InlineData("no member")]
    public void ABodyWhoseThisIsNoOwnedValueHasNoSelf(string body)
    {
        object? member = body switch
        {
            "static member" => new Method("S", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Rig, Body = HandBuiltModel.Block() },
            "ordinary type" => f.Body(f.Counter, "M", null),
            _ => null,
        };

        Assert.Null(ThisPlaces.Root(member, HandBuiltModel.Block(), new ThisTiers()));
    }

    [Fact]
    public void AnExtensionMemberOverAnOwnedTypeHasItsReceiverAsSelf()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Engine, Receiver = new LocalVariable("self", f.Engine) };
        var member = new Method("M", f.Void, [], DeclarationFragments.Public) { DeclaringBlock = block, DeclaredThisTier = ThisTier.Owned, Body = HandBuiltModel.Block() };
        block.MethodsList.Add(member);

        Assert.Same(block.Receiver, ThisPlaces.Root(member, member.Body!, new ThisTiers()));
    }

    [Fact]
    public void ThisABareFieldAndAPathThroughThisAreRootedAtSelf()
    {
        var self = new LocalVariable("this", f.Rig);
        var rpm = Access(Access(This(f.Rig), f.First), f.Rpm);

        Assert.Equal(Place.Of(self), Place.Of(This(f.Rig), self));
        Assert.Equal(Place.Of(self).Child(f.First), Place.Of(Read(f.First), self));
        Assert.Equal(Place.Of(self).Child(f.First), Place.Of(Access(This(f.Rig), f.First), self));
        Assert.Null(Place.Of(rpm, self));
        Assert.Null(Place.Of(This(f.Rig), null));
        Assert.Null(Place.Of(Read(f.First), null));
    }

    [Theory]
    [InlineData("borrowed parameter", true)]
    [InlineData("frozen local", true)]
    [InlineData("ref parameter", true)]
    [InlineData("untiered ordinary parameter", false)]
    public void AFieldIsAChildOfALeaseRootByItsDeclaredShape(string root, bool child)
    {
        var holder = root switch
        {
            "borrowed parameter" => Bound(Parameter("b", f.Dog, OwnershipKind.Borrowed)),
            "frozen local" => Local("v", f.Dog, OwnershipKind.Frozen),
            "ref parameter" => Bound(new Parameter("r", f.Dog, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted))),
            _ => Bound(Parameter("p", f.Dog, OwnershipKind.Unrestricted)),
        };
        var field = Access(Ref(holder), f.Collar);

        Assert.Equal(child ? Place.Of(holder).Child(f.Collar) : null, Place.Of(field, self: null));
        Assert.Null(Place.Of(field));
    }

    [Fact]
    public void ARefLocalIsThePlaceItsReferentNames()
    {
        var rig = Local("rig", f.Rig, OwnershipKind.Owned);
        var alias = new LocalVariable("r", f.Engine) { IsRef = true };
        Expression referent = Access(Ref(rig), f.First);

        Assert.Equal(Place.Of(rig).Child(f.First), Place.Of(Ref(alias), null, local => ReferenceEquals(local, alias) ? referent : null));
        Assert.Equal(Place.Of(alias), Place.Of(Ref(alias), null));
    }

    [Fact]
    public void NearestClimbsToTheSelfThatHoldsACopyableField()
    {
        var self = new LocalVariable("this", f.Ticket);

        Assert.Equal(Place.Of(self), Place.Nearest(Access(This(f.Ticket), f.Id), self));
        Assert.Null(Place.Nearest(Access(This(f.Ticket), f.Id)));
    }
}