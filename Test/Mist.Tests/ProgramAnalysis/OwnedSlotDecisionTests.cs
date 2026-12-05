using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData("unmarked field of a linear type")]
    [InlineData("unmarked owned-typed field of a subclass")]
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
    [InlineData("a field of an owned type read through a local", true)]
    [InlineData("a field of an ordinary type read through a local", false)]
    [InlineData("an owned tuple's element read through a local", true)]
    public void ATargetIsAnOwningSlotWhenTheFieldItNamesIsOne(string shape, bool owned)
    {
        var tuple = Tuple(f.Engine, f.Int32);
        var target = shape switch
        {
            "a field of an owned type read through a local" => Access(Ref(Local("e", f.Engine)), f.Rpm),
            "a field of an ordinary type read through a local" => Access(Ref(Local("c", f.Counter)), f.Count),
            _ => Access(Ref(Local("t", tuple)), tuple.PositionalFields[0]),
        };

        Assert.Equal(owned, OwnedSlots.IsOwned(target, f.Clones()));
    }

    private (Field Field, IMistType? Holder) Slot(string shape)
    {
        return shape switch
        {
            "owned" => (f.Rpm, f.Engine),
            "linear" => (f.Id, f.Ticket),
            "affine" => (f.Held, f.Pass),
            "unmarked subclass" => (f.Age, f.Dog),
            "unmarked field of a linear type" => (f.First, f.Rig),
            "unmarked owned-typed field of a subclass" => (f.Collar, f.Dog),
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