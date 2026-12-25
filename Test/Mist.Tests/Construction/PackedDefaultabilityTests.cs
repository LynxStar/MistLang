using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class PackedDefaultabilityTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly StructType number = new("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };

    [Theory]
    [InlineData("plain", null, true)]
    [InlineData("plain", 0L, true)]
    [InlineData("plain", 3L, true)]
    [InlineData("constructed", null, true)]
    [InlineData("constructed", 0L, true)]
    [InlineData("constructed", 3L, false)]
    public void PackedStorageStartsFromZeroBitsUnlessTheHeldTypeDeclaresAnotherStart(string shape, long? start, bool expected)
    {
        Assert.Equal(expected, Defaultability.HasDefault(Packed(Held(shape, start))));
    }

    [Theory]
    [InlineData("plain", 3L, true, true)]
    [InlineData("constructed", null, false, true)]
    [InlineData("constructed", 3L, false, false)]
    public void AHeldPackNeedsNoDefaultOfItsOwnUnlessAnElementDeclaresAStart(string shape, long? start, bool alone, bool packed)
    {
        var bag = shapes.Type("Bag", isStruct: true);
        var pack = Parameter(bag, "Ts");
        pack.PackKind = TypePackKind.Unbracketed;
        _ = Slot(bag, "Item", new TupleType([new SpreadType(pack)]));

        var closed = Construct(bag, new LiftedType(HandBuiltModel.Class("Type"), new TypePackValue([Held(shape, start), number])));

        Assert.Equal(alone, Defaultability.HasDefault(closed));
        Assert.Equal(packed, Defaultability.HasDefault(Packed(closed)));
    }

    [Theory]
    [InlineData("itself", true)]
    [InlineData("in a tuple", true)]
    [InlineData("in a field", true)]
    [InlineData("as a type argument", true)]
    [InlineData("in an unused argument", false)]
    public void ADeclaredStartIsFoundWhereverTheValueIsStored(string place, bool expected)
    {
        var held = Held("plain", 3L);

        Assert.Equal(expected, DeclaredStart.Within(place switch
        {
            "itself" => held,
            "in a tuple" => new TupleType([number, held]),
            "in a field" => Holding(held),
            "as a type argument" => Construct(shapes.Box(isStruct: true), held),
            _ => Construct(Unused(), held),
        }));
    }

    private ConcreteType Unused()
    {
        var unused = shapes.Type("Unused", isStruct: true);
        _ = Parameter(unused);
        return unused;
    }

    private ConcreteType Holding(IMistType held)
    {
        var holder = shapes.Type("Holder", isStruct: true);
        _ = Slot(holder, "Held", held);
        return holder;
    }

    private ConcreteType Held(string shape, long? start)
    {
        var held = shapes.Type("Held", isStruct: true);
        _ = Slot(held, "Level", number, start is { } value ? HandBuiltModel.Literal(number, value) : null);

        if(shape == "constructed")
        {
            _ = Constructor(held, number);
        }

        return held;
    }

    private ConcreteType Packed(IMistType held)
    {
        var owner = shapes.Type("Packet", isStruct: true);
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        ((StructType)owner).PackedRegions.Add(region);
        var field = new Field("Value", held, default, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        return owner;
    }
}