using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    [InlineData("owned struct", "u.StoredGauge")]
    [InlineData("readonly owned struct", null)]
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
    [InlineData("linear struct", "global::MistOwnership.PresentPayload(ref o)[0]")]
    [InlineData("affine struct", "global::MistOwnership.PresentPayload(ref o)[0]")]
    [InlineData("owned struct", "global::MistOwnership.PresentPayload(ref o)[0]")]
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
        Assert.Equal("global::MistOwnership.NarrowedPayload(in o)", StoredLocations.Of("o", StoredLocations.Carrier(narrowed), ticket, narrowed: true));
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
    [InlineData("owned struct", false, true)]
    [InlineData("linear class", false, false)]
    [InlineData("linear struct", true, false)]
    public void OnlyAUnionHoldingALocatedStructSharesItsValueWithACopy(string member, bool optional, bool expected)
    {
        var held = optional
            ? LendingConventionTests.Type("optional " + member)
            : new UnionType([LendingConventionTests.Type(member), LendingConventionTests.Type("owned class")]);

        Assert.Equal(expected, StoredLocations.SharedByCopy(held));
    }

    [Fact]
    public void AnOrdinaryUnionNeedsNoCloneToSeparateItsMutableMember()
    {
        var union = new UnionType([LendingConventionTests.Type("owned struct"), LendingConventionTests.Type("readonly owned struct")]);

        Assert.False(StoredLocations.SharedByCopy(union));
    }

    [Fact]
    public void AnOwnedParameterNarrowedToAConcreteStructUsesItsStorageOnlyForTheMatchingClosing()
    {
        var open = LendingConventionTests.Type("owned type parameter");
        var plain = LendingConventionTests.Type("owned struct");

        var location = StoredLocations.Of("p", open, plain);

        Assert.Contains("typeof(T) == typeof(Gauge)", location);
        Assert.Contains("Unsafe.As<T, Gauge>(ref p)", location);
        Assert.Contains("Unsafe.Unbox<Gauge>", location);
        Assert.Null(StoredLocations.Of("p", open, LendingConventionTests.Type("readonly owned struct")));
    }

    [Theory]
    [InlineData("linear struct", 1, false, true)]
    [InlineData("linear struct", 2, false, true)]
    [InlineData("affine struct", 3, false, true)]
    [InlineData("linear struct", 1, true, true)]
    [InlineData("linear struct", 2, true, true)]
    [InlineData("linear class", 1, false, false)]
    [InlineData("linear class", 2, true, false)]
    public void AGenericStructSharesWhatItsTypeArgumentsStore(string member, int depth, bool asUnionMember, bool expected)
    {
        var cell = HandBuiltModel.Struct("Cell");
        var parameter = new TypeParameter("T", 0, cell.Scope, cell);
        cell.TypeParametersList.Add(parameter);
        cell.FieldsList.Add(new Field("A", parameter, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        IMistType held = new UnionType([LendingConventionTests.Type(member), LendingConventionTests.Type("owned class")]);

        for(var i = 0; i < depth; i++)
        {
            held = new ConstructedType(cell, [held]);
        }

        if(asUnionMember)
        {
            held = new UnionType([held, LendingConventionTests.Type("owned class")]);
        }

        Assert.False(StoredLocations.SharedByCopy(cell));
        Assert.Equal(expected, StoredLocations.SharedByCopy(held));
    }
}