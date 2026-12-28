using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class EnumStorageTests
{
    [Fact]
    public void AClassPayloadDoesNotMakeItsEnumAReference()
    {
        var type = HandBuiltModel.Enum("Corner", HandBuiltModel.Class("Point"));
        var stored = new CsNamed("Example", "Corner");

        Assert.Equal(Held.ByValue, Representation.Holds(type));
        Assert.True(OptionalStorage.Choose(type, stored).Type is CsConstructed { Definition.Name: "Nullable", Arguments: [var inner] }
            && inner == stored);
    }

    [Fact]
    public void SparseFlagsKeepTheDeclaredSizeAndTheOffsetsOfTheOccupiedBytes()
    {
        var flags = new FlagValues((BigInteger.One << 1050) | 1, 8096 * 8, "0", []);

        var layout = FlagLayout.Choose(HandBuiltModel.Enum("Flags", new HandBuiltModel().Type("Int32")), flags);

        Assert.Equal(8096, layout.Size);
        Assert.Equal<int>([0, 131], layout.Offsets);
        Assert.Equal(4, FlagLayout.Byte(flags.Mask, 131));
    }

    [Fact]
    public void FlagTablesRefuseTheFirstBitPastTheArrayElementLimitAtTheLength()
    {
        var length = HandBuiltModel.Node(14);
        var type = HandBuiltModel.Enum("Flags", new HandBuiltModel().Type("Int32"));
        type.Packing = new PackedRegion(HandBuiltModel.Node(), true, 65536, null, length);
        var flags = new FlagValues(BigInteger.One, 524280, "0", []);

        Assert.Equal(65535, FlagLayout.Choose(type, flags).Size);

        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var refused = Assert.Throws<StorageDiagnosticException>(() => FlagLayout.Choose(type, flags with { Width = 524281 }));
        refused.Report(diagnostics);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.StorageTooLarge.Number, finding.Number);
        Assert.Equal(14, Assert.IsType<SourceRange>(finding.Location).Offset);
        Assert.Equal(new QuantityValue(65536), finding.Arguments[1]);
        Assert.Equal(new QuantityValue(65535), finding.Arguments[2]);
    }
}