using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "1")]
public sealed class StampablePackTests
{
    [Theory]
    [InlineData(TypeParameterConstraintKind.Stampable, null)]
    [InlineData(TypeParameterConstraintKind.Struct, "it is a type pack without a stampable constraint")]
    [InlineData(null, "it is a type pack without a stampable constraint")]
    public void ATupleOfAPackIsAsStampableAsThePackIsConstrained(TypeParameterConstraintKind? constraint, string? refusal)
    {
        var tuple = Tuple(length: null, constraint);

        Assert.Equal(refusal, Stampability.WhyNotStampable(tuple));
        Assert.Equal(refusal, PackedShape.Of(tuple).Error);
    }

    [Fact]
    public void ATupleOfAPackOfAnyLengthHasNoSizeUntilItIsClosed()
    {
        Assert.Equal("open", PackedShape.Of(Tuple(length: null, TypeParameterConstraintKind.Stampable)).Kind);
    }

    [Fact]
    public void AnElementOfAPackIsStoredInTheRegionOfItsPack()
    {
        var owner = HandBuiltModel.Struct("Packet");
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        var pack = new Field("Item", Tuple(length: 2, TypeParameterConstraintKind.Stampable), default, default) { DeclaringType = owner };
        owner.FieldsList.Add(pack);
        region.Entries.Add(new PackedEntry(pack, 0, HandBuiltModel.Node()));
        var element = new Field("Item1", owner, default, default) { StorageSource = pack, StorageElementIndex = 0 };

        Assert.Same(owner, PackedStorage.Owner(element));
        Assert.Same(region, PackedStorage.Region(element));
    }

    private static TupleType Tuple(int? length, TypeParameterConstraintKind? constraint)
    {
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed, PackLength = length };

        if(constraint is { } kind)
        {
            pack.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return new TupleType([new SpreadType(pack)]);
    }
}