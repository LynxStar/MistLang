using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OwnedSlotDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("owned")]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("unmarked subclass")]
    [InlineData("generic owned")]
    [InlineData("owned tuple element")]
    [InlineData("named owned tuple element")]
    public void EveryInstanceFieldOfAnOwnedTypeIsAnOwningSlot(string shape)
    {
        var (field, holder) = Slot(shape);

        Assert.True(OwnedSlots.IsOwned(field, holder, f.Clones()));
    }

    [Theory]
    [InlineData("static")]
    [InlineData("ordinary")]
    [InlineData("copyable tuple element")]
    [InlineData("tuple element with no holder")]
    public void AStaticFieldOrAFieldOfAnOrdinaryTypeIsNoOwningSlot(string shape)
    {
        var (field, holder) = Slot(shape);

        Assert.False(OwnedSlots.IsOwned(field, holder, f.Clones()));
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("unmarked subclass")]
    public void AnUnmarkedFieldOfANewlyOwnedTypeIsNoSlotTheOtherReadersSee(string shape)
    {
        var (field, holder) = shape switch
        {
            "linear" => (f.First, f.Rig),
            "affine" => (f.Held, f.Pass),
            _ => (f.Collar, (IMistType)f.Dog),
        };

        Assert.True(OwnedSlots.IsOwned(field, holder, f.Clones()));
        Assert.False(OwnedSlots.IsV2(field));
        Assert.Equal(Origin.External, Origins.Through(Origin.Own, field, holder));
    }

    [Theory]
    [InlineData("owned Engine", true)]
    [InlineData("Ticket?", true)]
    [InlineData("owned Counter", true)]
    [InlineData("owned Margin", true)]
    [InlineData("owned Vec2", false)]
    [InlineData("Engine", false)]
    public void AnOwnedValueIsTrackedAtTheOwnedTierOrByItsDiscipline(string local, bool tracked)
    {
        var variable = local switch
        {
            "owned Engine" => Local("e", f.Engine, OwnershipKind.Owned),
            "Ticket?" => Local("t", new UnionType([f.Ticket, f.Void])),
            "owned Counter" => Local("c", f.Counter, OwnershipKind.Owned),
            "owned Margin" => Local("m", f.Margin, OwnershipKind.Owned),
            "owned Vec2" => Local("v", f.Vec2, OwnershipKind.Owned),
            _ => Local("e", f.Engine),
        };

        Assert.Equal(tracked, OwnershipAnalyzer.Tracked(variable));
    }

    [Fact]
    public void AnImplicitCallDemandsTheCalleesTier()
    {
        var give = f.Method(f.Engine, "Give", ThisTier.Owned);
        var finish = f.Body(f.Engine, "Finish", null, Run(Call(give)));

        Assert.Equal(ThisTier.Owned, new ThisTiers().Inferred(finish));
    }

    [Theory]
    [InlineData("exchange")]
    [InlineData("assignment")]
    [InlineData("through a bare field")]
    public void WritingAnOwnedSlotBeneathThisDemandsBorrowed(string shape)
    {
        var self = This(f.Rig);
        var three = HandBuiltModel.Literal(f.Int32, 3L);
        Expression write = shape switch
        {
            "exchange" => new ReplaceExpression(HandBuiltModel.Node(), Access(Access(self, f.First), f.Rpm), three, f.Int32),
            "assignment" => Assign(Access(Access(self, f.First), f.Rpm), three),
            _ => Assign(Access(Read(f.First), f.Rpm), three),
        };

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(f.Body(f.Rig, "Tune", null, Run(write))));
    }

    [Theory]
    [InlineData("call", ThisTier.Borrowed)]
    [InlineData("owned argument", ThisTier.Borrowed)]
    [InlineData("frozen argument", ThisTier.Frozen)]
    [InlineData("copyable argument", ThisTier.None)]
    public void UsingAnOwnedPathOfThisDemandsItsTierCappedAtBorrowed(string use, ThisTier expected)
    {
        var self = This(f.Rig);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var project = Static("Project", f.Int32, Parameter("amount", f.Int32, OwnershipKind.Owned));
        Expression expression = use switch
        {
            "call" => CallOn(Access(self, f.First), f.Rev, 0, HandBuiltModel.Literal(f.Int32, 1L)),
            "owned argument" => Call(keep, Access(self, f.First)),
            "frozen argument" => Call(look, Access(self, f.First)),
            _ => Call(project, Access(Access(self, f.First), f.Rpm)),
        };

        Assert.Equal(expected, new ThisTiers().Inferred(f.Body(f.Rig, "Use", null, Run(expression))));
    }

    [Theory]
    [InlineData("lends this")]
    [InlineData("binds this")]
    [InlineData("calls a base member")]
    public void ABodyThatReachesThisWholeWritesEveryOwnedField(string shape)
    {
        var touch = Static("Touch", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed));
        var me = Local("me", f.Rig, infers: true);
        var shed = f.Method(f.Animal, "Shed", null);
        var (reset, fields) = shape switch
        {
            "lends this" => (f.Body(f.Rig, "Reset", null, Run(Call(touch, This(f.Rig)))), new[] { f.First, f.Second }),
            "binds this" => (f.Body(f.Rig, "Reset", null, Declare(me, This(f.Rig))), [f.First, f.Second]),
            _ => (f.Body(f.Dog, "Reset", null, Run(Call(shed))), [f.Age, f.Legs]),
        };

        var uses = new ThisTiers().FieldUses(reset);

        Assert.All(fields, field => Assert.True(uses[field].HasFlag(FieldUse.Writes), field.Name));
    }

    [Fact]
    public void ABodyThatOnlyLendsThisFrozenWritesNoField()
    {
        var look = Static("Look", f.Void, Parameter("r", f.Rig, OwnershipKind.Frozen));

        Assert.Empty(new ThisTiers().FieldUses(f.Body(f.Rig, "Peek", null, Run(Call(look, This(f.Rig))))));
    }

    private (Field Field, IMistType? Holder) Slot(string shape)
    {
        return shape switch
        {
            "owned" => (f.Rpm, f.Engine),
            "linear" => (f.Id, f.Ticket),
            "affine" => (f.Held, f.Pass),
            "unmarked subclass" => (f.Age, f.Dog),
            "generic owned" => (f.Item, new ConstructedType(f.Shelf, [f.Engine])),
            "owned tuple element" => TupleElement(Tuple(f.Engine, f.Int32), named: false),
            "named owned tuple element" => TupleElement(Tuple(f.Engine, f.Int32), named: true),
            "static" => (new Field("Made", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Engine }, f.Engine),
            "ordinary" => (f.Count, f.Counter),
            "copyable tuple element" => TupleElement(Tuple(f.Int32, f.Int32), named: false),
            _ => (Tuple(f.Engine, f.Int32).PositionalFields[0], null),
        };
    }

    private static (Field Field, IMistType Holder) TupleElement(TupleType tuple, bool named)
    {
        if(!named)
        {
            return (tuple.PositionalFields[0], tuple);
        }

        var labelled = new NamedTupleType(tuple, ["engine", "count"]);
        return (labelled.Fields.Single(field => field.Name == "engine"), labelled);
    }
}