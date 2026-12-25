using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "1")]
public sealed class PackedEnumConversionTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void AnUnbackedEnumDoesNotLeakItsStorageNumber()
    {
        var flags = Flags(null, false);
        Assert.Null(EnumClosings.Underlying(flags));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(flags, built.Type("Byte")));
        Assert.Contains("backing type", PackedEnumNumbers.Refusal(flags, built.Type("Byte")), StringComparison.Ordinal);
    }

    [Fact]
    public void ALengthRequiresAnExplicitNumberAtLeastAsWide()
    {
        var flags = Flags(3, false);
        Assert.Null(EnumClosings.Underlying(flags));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(flags, built.Type("UInt32")));
        Assert.Equal(ConversionKind.Explicit, ConversionClassifier.ClassifyBuiltInCast(flags, built.Type("UInt32"), built.Interner));
        Assert.Null(PackedEnumNumbers.Refusal(built.Type("UInt32"), flags));
        Assert.NotNull(PackedEnumNumbers.Refusal(built.Type("UInt16"), flags));
    }

    [Fact]
    public void ABackingExposesItsNumberButAWideLengthDoesNot()
    {
        var backed = Flags(null, true);
        Assert.Same(backed.UnderlyingType, EnumClosings.Underlying(backed));
        Assert.Null(PackedEnumNumbers.Refusal(backed, built.Type("Byte")));
        Assert.Contains("eight bytes", PackedEnumNumbers.Refusal(Flags(9, false), built.Type("UInt64")), StringComparison.Ordinal);
    }

    private EnumType Flags(int? bytes, bool backing)
    {
        return new EnumType("Access", "Probe", null, null, null)
        {
            IsFlags = true,
            HasFlagBacking = backing,
            UnderlyingType = built.Type("Byte"),
            FlagWidth = bytes is { } length ? length * 8 : 8,
            Packing = new PackedRegion(HandBuiltModel.Node(), true, bytes, null),
        };
    }
}