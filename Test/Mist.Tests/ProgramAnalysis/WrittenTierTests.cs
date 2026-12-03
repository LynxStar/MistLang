using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class WrittenTierTests
{
    private readonly ClassType engine = HandBuiltModel.Class("Engine");
    private readonly ClassType counter = HandBuiltModel.Class("Counter");

    [Theory]
    [InlineData(false, false, OwnershipKind.Unrestricted, "None")]
    [InlineData(false, false, OwnershipKind.Owned, "Owned")]
    [InlineData(false, false, OwnershipKind.Borrowed, "Borrowed")]
    [InlineData(false, false, OwnershipKind.Frozen, "Frozen")]
    [InlineData(false, true, OwnershipKind.Borrowed, "SlotBorrow")]
    [InlineData(true, true, OwnershipKind.Borrowed, "SlotBorrow")]
    [InlineData(true, true, OwnershipKind.Unrestricted, "ReadonlyRef")]
    [InlineData(false, true, OwnershipKind.Unrestricted, "Ref")]
    [InlineData(true, false, OwnershipKind.Unrestricted, "None")]
    [InlineData(false, true, OwnershipKind.Frozen, "RefWithSpecifier")]
    [InlineData(true, true, OwnershipKind.Frozen, "RefWithSpecifier")]
    [InlineData(false, true, OwnershipKind.Owned, "Owned")]
    [InlineData(true, true, OwnershipKind.Owned, "Owned")]
    public void EachParameterSpellingReadsAsItsTier(bool isReadonly, bool isRef, OwnershipKind ownership, string expected)
    {
        var parameter = new Parameter("p", engine, new ParameterModifier(isReadonly, isRef, ownership));

        Assert.Equal(expected, WrittenTiers.Of(parameter).Tier.ToString());
        Assert.Equal(ownership != OwnershipKind.Unrestricted, WrittenTiers.Of(parameter).WritesKeyword);
    }

    [Theory]
    [InlineData(false, OwnershipKind.Frozen, "RefWithSpecifier")]
    [InlineData(true, OwnershipKind.Frozen, "RefWithSpecifier")]
    [InlineData(false, OwnershipKind.Owned, "Owned")]
    [InlineData(true, OwnershipKind.Owned, "Owned")]
    [InlineData(false, OwnershipKind.Borrowed, "SlotBorrow")]
    public void RefFirstParameterSpellingReadsAsItsTier(bool isReadonly, OwnershipKind ownership, string expected)
    {
        var parameter = new Parameter("p", engine, new ParameterModifier(isReadonly, true, ownership))
        {
            DeclarationNode = DeclarationFragments.At<ParameterNode>(37),
            RefPrecedesOwnership = true,
        };

        Assert.Equal(expected, WrittenTiers.Of(parameter).Tier.ToString());
    }

    [Fact]
    public void ALocalIsReadByWhatItWroteNotByWhatTheBinderPromoted()
    {
        var promoted = new LocalVariable("r", counter) { Ownership = OwnershipKind.Owned };
        var written = new LocalVariable("c", counter) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var alias = new LocalVariable("a", counter) { IsRef = true, IsReadonly = true };

        Assert.Equal(WrittenTier.None, WrittenTiers.Of(promoted));
        Assert.Equal(new WrittenTier(Tier.Owned, WritesKeyword: true), WrittenTiers.Of(written));
        Assert.Equal(Tier.ReadonlyRef, WrittenTiers.Of(alias).Tier);
    }
}