using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PackedCastSelectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnUnrelatedConversionDoesNotOwnThePackedNumericRoute(bool outgoing, bool synthesized)
    {
        var built = new HandBuiltModel();
        var packed = HandBuiltModel.Struct("Packet");
        packed.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, 1, null));
        var number = built.Type("Byte");
        var unrelated = HandBuiltModel.Struct("Other");
        _ = outgoing
            ? HandBuiltModel.Conversion(packed, unrelated, number, isImplicit: false)
            : HandBuiltModel.Conversion(packed, synthesized ? unrelated : built.Type("String"), packed, isImplicit: false);
        if(synthesized)
        {
            packed.CloneSource = unrelated;
            packed.CloneSourceType = unrelated;
        }

        Assert.Empty(outgoing ? CastOperatorSelection.Best(packed, number, built.Interner)
            : CastOperatorSelection.Best(number, packed, built.Interner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnApplicableDeclaredConversionStillOwnsThePackedNumericRoute(bool outgoing)
    {
        var built = new HandBuiltModel();
        var packed = HandBuiltModel.Struct("Packet");
        packed.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, 1, null));
        var number = built.Type("Byte");
        var declared = outgoing ? HandBuiltModel.Conversion(packed, packed, number, isImplicit: false)
            : HandBuiltModel.Conversion(packed, number, packed, isImplicit: false);

        var selected = Assert.Single(outgoing ? CastOperatorSelection.Best(packed, number, built.Interner)
            : CastOperatorSelection.Best(number, packed, built.Interner));

        Assert.Same(declared, selected.Operator);
    }
}