using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StoredLocationDecisionTests
{
    [Theory]
    [InlineData("linear struct", "u.StoredTicket")]
    [InlineData("affine struct", "u.StoredChit")]
    [InlineData("refined linear struct", "u.StoredTicket")]
    [InlineData("owned struct", null)]
    [InlineData("linear class", null)]
    [InlineData("linear type parameter", null)]
    public void AUnionReachesOnlyALocatedStructMember(string member, string? expected)
    {
        var bound = LendingConventionTests.Type(member);
        var union = new UnionType([bound, LendingConventionTests.Type("owned class")]);

        Assert.Equal(expected, StoredLocations.Of("u", union, bound));
        Assert.Equal(expected is not null, StoredLocations.InCarrier(bound));
    }

    [Theory]
    [InlineData("linear struct", "MistOwnership.PresentPayload(ref o)[0]")]
    [InlineData("affine struct", "MistOwnership.PresentPayload(ref o)[0]")]
    [InlineData("owned struct", "MistOwnership.PresentPayload(ref o)[0]")]
    [InlineData("linear class", null)]
    public void AnOptionalReachesItsValuePayload(string payload, string? expected)
    {
        var bound = LendingConventionTests.Type(payload);

        Assert.Equal(expected, StoredLocations.Of("o", LendingConventionTests.Type("optional " + payload), bound));
    }

    [Fact]
    public void ANarrowedLocalIsReachedThroughTheCarrierItDeclares()
    {
        var ticket = LendingConventionTests.Type("linear struct");
        var local = new LocalVariable("o", LendingConventionTests.Type("optional linear struct"));
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), local, ticket);
        var plain = new LocalReferenceExpression(HandBuiltModel.Node(), local);

        Assert.Same(local.Type, StoredLocations.Carrier(narrowed));
        Assert.Same(local.Type, StoredLocations.Carrier(plain));
        Assert.Equal("MistOwnership.NarrowedPayload(in o)", StoredLocations.Of("o", StoredLocations.Carrier(narrowed), ticket, narrowed: true));
    }

    [Fact]
    public void TheCarrierItselfIsItsOwnLocationAndAnAbsentMemberHasNone()
    {
        var ticket = LendingConventionTests.Type("linear struct");
        var chit = LendingConventionTests.Type("affine struct");
        var union = new UnionType([ticket, LendingConventionTests.Type("owned class")]);

        Assert.Equal("u", StoredLocations.Of("u", union, union));
        Assert.Equal("t", StoredLocations.Of("t", ticket, ticket));
        Assert.Null(StoredLocations.Of("u", union, chit));
        Assert.Null(StoredLocations.Of("o", LendingConventionTests.Type("optional linear struct"), chit));
    }

    [Theory]
    [InlineData("linear struct", false, true)]
    [InlineData("affine struct", false, true)]
    [InlineData("owned struct", false, false)]
    [InlineData("linear class", false, false)]
    [InlineData("linear struct", true, false)]
    public void OnlyAUnionHoldingALocatedStructSharesItsValueWithACopy(string member, bool optional, bool expected)
    {
        var held = optional
            ? LendingConventionTests.Type("optional " + member)
            : new UnionType([LendingConventionTests.Type(member), LendingConventionTests.Type("owned class")]);

        Assert.Equal(expected, StoredLocations.SharedByCopy(held));
    }
}