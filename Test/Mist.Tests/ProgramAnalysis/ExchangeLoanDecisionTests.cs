using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using Action = Mist.ProgramAnalysis.Rules.OwnershipFlow.Action;
using Held = Mist.ProgramAnalysis.Rules.OwnershipFlow.Held;
using Lease = Mist.ProgramAnalysis.Rules.OwnershipFlow.Lease;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The truth-table rows an exchange and a <c>ref</c> loan rest on (ownership-v3 Requirements 8.7 and 9.4): an exchange needs
/// a Live location, so every lease forbids it and every other state blocks it; a <c>ref</c> loan whose location runs below
/// its place survives a write of that location but not one of the place holding it; and where a <c>ref</c> local or argument
/// is lent.
/// </summary>
[Trait("Tier", "1")]
public sealed class ExchangeLoanDecisionTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car = Class("Car", new MemberModifiers { IsOwned = true });
    private readonly Field main;
    private readonly LocalVariable self;

    public ExchangeLoanDecisionTests()
    {
        main = Hold(car, "Main", f.Engine);
        self = new LocalVariable("this", car);
    }

    [Theory]
    [InlineData("Slot")]
    [InlineData("Ref")]
    [InlineData("ReadonlyRef")]
    [InlineData("Frozen")]
    [InlineData("Borrowed")]
    [InlineData("Copied")]
    public void EveryLeaseForbidsAnExchange(string kind)
    {
        Assert.True(OwnershipFlow.RequiresLive(Action.Exchange));
        Assert.True(OwnershipFlow.Forbids(Enum.Parse<Lease>(kind), Action.Exchange, self: false));
    }

    [Theory]
    [InlineData("Ref", true, true, true)]
    [InlineData("ReadonlyRef", true, true, true)]
    [InlineData("Ref", false, true, false)]
    [InlineData("Ref", true, false, false)]
    [InlineData("ReadonlyRef", true, false, false)]
    public void AnInteriorRefLoanForbidsOnlyAWriteOfThePlaceItRunsBelow(string kind, bool self, bool interior, bool forbidden)
    {
        Assert.Equal(forbidden, OwnershipFlow.Forbids(Enum.Parse<Lease>(kind), Action.Write, self, interior));
    }

    [Theory]
    [InlineData("Live", "Exchange", false)]
    [InlineData("ReadonlyRef", "Exchange", true)]
    [InlineData("Copied", "Exchange", true)]
    [InlineData("Frozen", "Exchange", true)]
    [InlineData("Borrowed", "Exchange", true)]
    [InlineData("Moved", "Exchange", true)]
    [InlineData("ReadonlyRef", "Write", true)]
    [InlineData("ReadonlyRef", "Read", false)]
    [InlineData("Ref", "Exchange", true)]
    [InlineData("Ref", "Write", true)]
    [InlineData("Ref", "Read", false)]
    [InlineData("Moved", "Write", false)]
    public void ALocationIsExchangedOnlyLiveAndAHolderIsNotWrittenOverAnAliasInsideIt(string held, string action, bool blocked)
    {
        Assert.Equal(blocked, OwnershipFlow.Blocks(Enum.Parse<Held>(held), Enum.Parse<Action>(action)));
    }

    [Fact]
    public void AnExchangeEndsAPinnedPlaceOrItsHolderButNotASibling()
    {
        var rig = Local("r", f.Rig, ProgramModel.Model.Enums.OwnershipKind.Owned);
        var first = Place.Of(rig).Child(f.First);
        var pin = new OwnershipFlow.Pin(first, Action.Borrow, Copied: false, ByLocation: false, Call: new object());

        Assert.True(OwnershipFlow.Changes(pin, first, Action.Exchange, byLocation: false));
        Assert.True(OwnershipFlow.Changes(pin, Place.Of(rig), Action.Exchange, byLocation: false));
        Assert.False(OwnershipFlow.Changes(pin, Place.Of(rig).Child(f.Second), Action.Exchange, byLocation: false));
    }

    [Theory]
    [InlineData("an owned field", false)]
    [InlineData("a copyable field below it", true)]
    [InlineData("a ref local over a copyable field below it", true)]
    [InlineData("a ref-returning call with no body on it", true)]
    public void ARefLendsTheNearestPlaceAndIsInteriorBelowIt(string location, bool interior)
    {
        var alias = new LocalVariable("r", f.Int32) { IsRef = true };
        var field = Access(This(car), main);
        var bodiless = new Method("IdRef", f.Int32, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Engine };
        Expression lent = location switch
        {
            "an owned field" => field,
            "a copyable field below it" => Access(field, f.Rpm),
            "a ref local over a copyable field below it" => Ref(alias),
            _ => CallOn(field, bodiless),
        };

        var loan = Assert.Single(RefLoans.Of(lent, self, local => ReferenceEquals(local, alias) ? Access(field, f.Rpm) : null));

        Assert.Equal(Place.Of(self).Child(main), loan.Place);
        Assert.Equal(interior, loan.Interior);
    }
}