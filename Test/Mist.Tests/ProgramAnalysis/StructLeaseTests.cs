using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class StructLeaseTests
{
    private static readonly IMistType Ticket = LendingConventionTests.Type("linear struct");

    [Theory]
    [InlineData("field of a class local", false)]
    [InlineData("local", false)]
    [InlineData("field of a class this", false)]
    [InlineData("property", true)]
    [InlineData("field of a struct this", true)]
    [InlineData("call", true)]
    public void ALeaseHoldsItsLendersLocationOnlyWhereItsInitializerNamesStorage(string lender, bool capped)
    {
        var local = Local("s", Ticket, infers: true);
        var initializer = Lender(lender);

        Assert.Equal(capped, StructLeases.Capped(local, [initializer], Declare(local, initializer), captured: false));
    }

    [Fact]
    public void ACapturedLeaseCannotHoldALocation()
    {
        var local = Local("s", Ticket, infers: true);
        var initializer = Lender("local");

        Assert.True(StructLeases.Capped(local, [initializer], Declare(local, initializer), captured: true));
    }

    [Fact]
    public void ALeaseGivenItsValueLaterOrTwiceCannotHoldALocation()
    {
        var local = Local("s", Ticket, infers: true);
        var first = Lender("local");
        var second = Lender("field of a class local");

        Assert.True(StructLeases.Capped(local, [first], Declare(local, null), captured: false));
        Assert.True(StructLeases.Capped(local, [first, second], Declare(local, first), captured: false));
        Assert.True(StructLeases.Capped(local, [first], home: null, captured: false));
    }

    private static Expression Lender(string shape)
    {
        var holder = HandBuiltModel.OwnedClass("Holder");
        var field = Hold(holder, "T", Ticket);
        var rig = HandBuiltModel.OwnedStruct("Rig");
        var held = Hold(rig, "T", Ticket);
        var property = new Property("P", Ticket, DeclarationFragments.Public) { DeclaringType = holder };
        var h = Ref(Local("h", holder));
        return shape switch
        {
            "field of a class local" => Access(h, field),
            "local" => Ref(Local("t", Ticket)),
            "field of a class this" => Access(This(holder), field),
            "property" => new MemberAccessExpression(HandBuiltModel.Node(), h, "P", Ticket, member: new PropertyResult(property, holder, [])),
            "field of a struct this" => Access(This(rig), held),
            "call" => new InvocationExpression(HandBuiltModel.Node(), h, [], Ticket, Static("Make", Ticket), []),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}