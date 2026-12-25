using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StorageLimitsTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);

    [Theory]
    [InlineData("packed", 100)]
    [InlineData("tuple", 200)]
    [InlineData("holder", 104)]
    [InlineData("group", 108)]
    [InlineData("optional", 100)]
    [InlineData("construction", 100)]
    [InlineData("reference", 0)]
    public void AValueCountsTheBytesItIsSureToTake(string kind, int bytes)
    {
        var packed = Packed(100);
        IMistType type = kind switch
        {
            "tuple" => new TupleType([packed, packed]),
            "holder" => Holder(packed, shapes.Integer),
            "group" => Group(packed),
            "optional" => new UnionType([packed, new ClassType("Void", "Standard", null, null, null)]),
            "construction" => Construct(shapes.Box(isStruct: true), packed),
            "reference" => shapes.Box(),
            _ => packed,
        };

        Assert.Equal(bytes, new StorageLimits(diagnostics).Bytes(type));
    }

    [Theory]
    [InlineData(StorageLimits.Element, false)]
    [InlineData(StorageLimits.Element + 1, true)]
    public void AnArrayElementIsRefusedPastItsLimit(int bytes, bool refused)
    {
        new StorageLimits(diagnostics).CheckElement(HandBuiltModel.Node(), Packed(bytes), "an array element");

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
    }

    [Theory]
    [InlineData("enum", StorageLimits.Element, false)]
    [InlineData("enum", StorageLimits.Element + 1, true)]
    [InlineData("storage", int.MaxValue, false)]
    [InlineData("storage", int.MaxValue + 1L, true)]
    [InlineData("class field", StorageLimits.Fields, false)]
    [InlineData("class field", StorageLimits.Fields + 1, true)]
    [InlineData("struct field", StorageLimits.Fields + 1, false)]
    public void ADeclarationIsRefusedPastItsLimit(string kind, long bytes, bool refused)
    {
        var declared = kind switch
        {
            "enum" => new EnumType("Access", "Probe", null, null, null) { IsFlags = true, Packing = Region(bytes), FlagWidth = bytes * 8 },
            "storage" => Packed(bytes),
            _ => (MistType)Holder(kind == "struct field", Packed(bytes)),
        };

        new StorageLimits(diagnostics).CheckDeclaration(declared);

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
    }

    private ConcreteType Holder(params IMistType[] held)
    {
        return Holder(isStruct: true, held);
    }

    private ConcreteType Holder(bool isStruct, params IMistType[] held)
    {
        var holder = shapes.Type("Holder", isStruct);
        foreach(var (type, index) in held.Select((type, index) => (type, index)))
        {
            _ = Slot(holder, $"Held{index}", type);
        }

        return holder;
    }

    private ConcreteType Group(IMistType beside)
    {
        var holder = Holder(beside);
        var region = new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), false, 8, null);
        region.Entries.Add(new PackedEntry(Slot(holder, "Count", shapes.Integer), 0, HandBuiltModel.Node()));
        holder.PackedRegions.Add(region);
        return holder;
    }

    private static StructType Packed(long bytes)
    {
        var type = HandBuiltModel.Struct("Large");
        type.PackedRegions.Add(Region(bytes));
        return type;
    }

    private static PackedRegion Region(long bytes)
    {
        return new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), true, bytes, null);
    }
}