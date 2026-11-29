using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using Action = Mist.ProgramAnalysis.Rules.OwnershipFlow.Action;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The pin rows of ownership-v3 Requirement 7, against a pin on <c>h.Inner</c>, where <c>h</c> holds a struct <c>Inner</c>
/// whose field <c>Deep</c> holds another struct whose field <c>Leaf</c> is a class, which a by-location borrow reaches
/// only up to that class.
/// </summary>
[Trait("Tier", "1")]
public sealed class OperandPinDecisionTests
{
    private readonly Place holder;
    private readonly Place pinned;
    private readonly Place deep;
    private readonly Place leaf;
    private readonly Place sibling;
    private readonly Place beyond;

    public OperandPinDecisionTests()
    {
        var f = new OwnedSlotFragments();
        var outer = OwnedClass("Outer");
        var inner = HandBuiltModel.OwnedStruct("Inner");
        var deeper = HandBuiltModel.OwnedStruct("Deeper");
        var innerField = Hold(outer, "Inner", inner);
        var siblingField = Hold(outer, "Other", f.Engine);
        var deepField = Hold(inner, "Deep", deeper);
        var leafField = Hold(deeper, "Leaf", f.Engine);

        holder = Place.Of(new LocalVariable("h", outer));
        pinned = holder.Child(innerField);
        deep = pinned.Child(deepField);
        leaf = deep.Child(leafField);
        sibling = holder.Child(siblingField);
        beyond = leaf.Child(f.Rpm);
    }

    [Theory]
    [InlineData("pinned", "Move", true)]
    [InlineData("pinned", "Write", true)]
    [InlineData("holder", "Move", true)]
    [InlineData("holder", "Write", true)]
    [InlineData("holder", "Borrow", true)]
    [InlineData("pinned", "Borrow", false)]
    [InlineData("pinned", "Freeze", false)]
    [InlineData("holder", "View", false)]
    [InlineData("deep", "Move", false)]
    [InlineData("deep", "Write", false)]
    [InlineData("sibling", "Move", false)]
    [InlineData("sibling", "Borrow", false)]
    public void APinForbidsEndingThePlaceOrAHolderAndBorrowingAHolder(string acted, string action, bool refused)
    {
        Assert.Equal(refused, OwnershipFlow.Changes(Pin(copied: false), PlaceOf(acted), Enum.Parse<Action>(action), byLocation: true));
    }

    [Theory]
    [InlineData("deep", "Move", false, true)]
    [InlineData("leaf", "Write", false, true)]
    [InlineData("pinned", "Borrow", true, true)]
    [InlineData("deep", "Borrow", true, true)]
    [InlineData("leaf", "Borrow", true, true)]
    [InlineData("beyond", "Borrow", true, false)]
    [InlineData("pinned", "Borrow", false, false)]
    [InlineData("deep", "Freeze", true, false)]
    [InlineData("sibling", "Move", false, false)]
    public void ACopiedPinAlsoForbidsChangingWhatTheCopyHolds(string acted, string action, bool byLocation, bool refused)
    {
        Assert.Equal(refused, OwnershipFlow.Changes(Pin(copied: true), PlaceOf(acted), Enum.Parse<Action>(action), byLocation));
    }

    [Theory]
    [InlineData("class", "sibling", "Move", true)]
    [InlineData("class", "sibling", "Write", true)]
    [InlineData("class", "sibling", "SlotBorrow", true)]
    [InlineData("class", "sibling", "Exchange", true)]
    [InlineData("class", "holder", "Move", true)]
    [InlineData("class", "holder", "Write", true)]
    [InlineData("class", "holder", "Borrow", false)]
    [InlineData("class", "sibling", "Borrow", false)]
    [InlineData("class", "sibling", "Freeze", false)]
    [InlineData("class", "pinned", "Move", false)]
    [InlineData("value", "pinned", "Move", true)]
    [InlineData("value", "holder", "Move", true)]
    [InlineData("value", "pinned", "Write", false)]
    [InlineData("value", "pinned", "SlotBorrow", false)]
    [InlineData("value", "holder", "Write", false)]
    [InlineData("value", "holder", "Borrow", false)]
    [InlineData("value", "deep", "Move", false)]
    public void AnAccessorsReceiverIsChangedOnlyWhenItOrAHolderIsEndedOrReplaced(string receiver, string acted, string action, bool refused)
    {
        var pin = new OwnershipFlow.Pin(receiver == "class" ? sibling : pinned, Action.View, Copied: false, ByLocation: false, Call: new object(), OnAccessor: true);

        Assert.Equal(refused, OwnershipFlow.Changes(pin, PlaceOf(acted), Enum.Parse<Action>(action), byLocation: false));
    }

    [Theory]
    [InlineData("sibling", "sibling", false)]
    [InlineData("sibling", "holder", true)]
    [InlineData("leaf", "deep", true)]
    [InlineData("leaf", "leaf", false)]
    public void AWriteOnlyBelowAPlaceChangesAnAccessorsReceiverOnlyWhenTheReceiverLiesBelowIt(string receiver, string acted, bool refused)
    {
        var pin = new OwnershipFlow.Pin(PlaceOf(receiver), Action.View, Copied: false, ByLocation: false, Call: new object(), OnAccessor: true);

        Assert.Equal(refused, OwnershipFlow.Changes(pin, PlaceOf(acted), Action.Write, byLocation: false, whole: false));
    }

    private OwnershipFlow.Pin Pin(bool copied)
    {
        return new OwnershipFlow.Pin(pinned, Action.Freeze, copied, ByLocation: false, Call: new object());
    }

    private Place PlaceOf(string name)
    {
        return name switch
        {
            "holder" => holder,
            "pinned" => pinned,
            "deep" => deep,
            "leaf" => leaf,
            "beyond" => beyond,
            _ => sibling,
        };
    }

    private static ProgramModel.Model.Types.ClassType OwnedClass(string name)
    {
        return Class(name, new MemberModifiers { IsOwned = true });
    }
}