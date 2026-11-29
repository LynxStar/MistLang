using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SlotMoveDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a field of this", "this.First")]
    [InlineData("a bare field", "First")]
    [InlineData("a field of a borrowed binding", "b.First")]
    [InlineData("a field of an owned binding", "r.First")]
    public void AnOwnedValueNamedByAFieldIsAMoveOutOfIt(string shape, string location)
    {
        var b = Bound(Parameter("b", f.Rig, OwnershipKind.Borrowed));
        var r = Local("r", f.Rig, OwnershipKind.Owned);
        Expression leaf = shape switch
        {
            "a field of this" => Access(This(f.Rig), f.First),
            "a bare field" => Read(f.First),
            "a field of a borrowed binding" => Access(Ref(b), f.First),
            _ => Access(Ref(r), f.First),
        };

        var move = SlotMoves.Refusal(leaf, UseKind.Argument, root: null, f.Clones());

        Assert.NotNull(move);
        Assert.Equal(location, move.Location);
        Assert.Equal("pass on", move.Action);
    }

    [Fact]
    public void AnUnclonableBorrowedRefParameterIsAMoveOutOfTheSlotItLends()
    {
        var s = Bound(Parameter("s", f.Ticket, OwnershipKind.Borrowed, isRef: true));

        var move = SlotMoves.Refusal(Ref(s), UseKind.Store, root: null, f.Clones());

        Assert.Equal(("s", "move out of"), (move?.Location, move?.Action));
    }

    [Fact]
    public void AFieldReachedThroughAFrozenBindingIsAMoveOutOfThatField()
    {
        var view = Bound(Parameter("view", f.Rig, OwnershipKind.Frozen));

        var move = SlotMoves.Refusal(Access(Ref(view), f.First), UseKind.Store, root: null, f.Clones());

        Assert.Equal(("view.First", "move out of"), (move?.Location, move?.Action));
    }

    [Theory]
    [InlineData(true, "this.First")]
    [InlineData(false, "First")]
    public void ARefLocalIsTheLocationItAliases(bool qualified, string location)
    {
        var alias = new LocalVariable("alias", f.Engine) { IsRef = true };
        var body = HandBuiltModel.Block(Declare(alias, qualified ? Access(This(f.Rig), f.First) : Read(f.First)));

        Assert.Equal(location, SlotMoves.Refusal(Ref(alias), UseKind.Return, body, f.Clones())?.Location);
    }

    [Theory]
    [InlineData("a clone of a field")]
    [InlineData("an owned local")]
    [InlineData("a copyable borrowed ref parameter")]
    [InlineData("a copyable field")]
    [InlineData("a construction")]
    public void WhatNamesNoOwningSlotOrMovesNothingIsNoMoveOutOfOne(string shape)
    {
        var count = Bound(Parameter("count", f.Int32, OwnershipKind.Borrowed, isRef: true));
        Expression leaf = shape switch
        {
            "a clone of a field" => new CloneExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.First)),
            "an owned local" => Ref(Local("e", f.Engine, OwnershipKind.Owned)),
            "a copyable borrowed ref parameter" => Ref(count),
            "a copyable field" => Access(This(f.Engine), f.Rpm),
            _ => New(f.Engine),
        };

        Assert.Null(SlotMoves.Refusal(leaf, UseKind.Store, root: null, f.Clones()));
    }

    [Fact]
    public void AnOwnDropMayConsumeAFieldItsTypeDeclaresAndDoesNotWrite()
    {
        var drop = f.Body(f.Rig, "Drop", null);

        Assert.True(SlotMoves.Consumable(Access(This(f.Rig), f.First), drop));
        Assert.True(SlotMoves.Consumable(Read(f.Second), drop));
    }

    [Fact]
    public void AnOwnDropMayNotConsumeAFieldItWritesOneItInheritsOrOneBelowAField()
    {
        var written = f.Body(f.Rig, "Drop", null, Run(Assign(Access(This(f.Rig), f.First), New(f.Engine))));
        var inherited = f.Body(f.Dog, "Drop", null);
        var below = Hold(f.Engine, "Spare", f.Engine);

        Assert.False(SlotMoves.Consumable(Access(This(f.Rig), f.First), written));
        Assert.False(SlotMoves.Consumable(Access(This(f.Dog), f.Legs), inherited));
        Assert.False(SlotMoves.Consumable(Access(Access(This(f.Rig), f.First), below), f.Body(f.Rig, "Drop", null)));
    }
}