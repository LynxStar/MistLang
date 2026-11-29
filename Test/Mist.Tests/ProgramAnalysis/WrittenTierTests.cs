using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What a declaration wrote, read apart from what the binder promotes, and the tier the other rules may then rely on.
/// </summary>
[Trait("Tier", "1")]
public sealed class WrittenTierTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData(false, false, OwnershipKind.Unrestricted, false, "None")]
    [InlineData(false, false, OwnershipKind.Owned, false, "Owned")]
    [InlineData(false, false, OwnershipKind.Borrowed, false, "Borrowed")]
    [InlineData(false, false, OwnershipKind.Frozen, false, "Frozen")]
    [InlineData(false, true, OwnershipKind.Borrowed, false, "SlotBorrow")]
    [InlineData(true, true, OwnershipKind.Unrestricted, false, "ReadonlyRef")]
    [InlineData(false, true, OwnershipKind.Unrestricted, false, "Ref")]
    [InlineData(true, false, OwnershipKind.Unrestricted, false, "None")]
    [InlineData(false, true, OwnershipKind.Frozen, true, "RefWithSpecifier")]
    [InlineData(true, true, OwnershipKind.Frozen, true, "RefWithSpecifier")]
    [InlineData(false, true, OwnershipKind.Owned, true, "Owned")]
    [InlineData(true, true, OwnershipKind.Owned, true, "Owned")]
    [InlineData(false, true, OwnershipKind.Borrowed, true, "SlotBorrow")]
    [InlineData(true, true, OwnershipKind.Borrowed, false, "SlotBorrow")]
    public void EachParameterSpellingReadsAsItsTier(bool isReadonly, bool isRef, OwnershipKind ownership, bool refFirst, string expected)
    {
        var parameter = Parameter("p", f.Engine, isReadonly, isRef, ownership, refFirst);

        Assert.Equal(expected, WrittenTiers.Of(parameter).Tier.ToString());
        Assert.Equal(ownership != OwnershipKind.Unrestricted, WrittenTiers.Of(parameter).WritesKeyword);
    }

    [Fact]
    public void ALocalIsReadByWhatItWroteNotByWhatTheBinderPromoted()
    {
        var promoted = new LocalVariable("r", f.Counter) { Ownership = OwnershipKind.Owned };
        var written = new LocalVariable("c", f.Counter) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var alias = new LocalVariable("a", f.Counter) { IsRef = true, IsReadonly = true };

        Assert.Equal(WrittenTier.None, WrittenTiers.Of(promoted));
        Assert.Equal(new WrittenTier(Tier.Owned, WritesKeyword: true), WrittenTiers.Of(written));
        Assert.Equal(Tier.ReadonlyRef, WrittenTiers.Of(alias).Tier);
    }
}