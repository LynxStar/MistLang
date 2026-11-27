using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RootTierTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("borrowed ref parameter", "SlotLease")]
    [InlineData("borrowed parameter", "Borrowed")]
    [InlineData("frozen local", "Frozen")]
    [InlineData("readonly ref parameter", "ReadonlyRef")]
    [InlineData("readonly ref local", "ReadonlyRef")]
    [InlineData("owned parameter", "Owned")]
    [InlineData("owned local", "Owned")]
    [InlineData("untiered linear local", "Owned")]
    [InlineData("bare ref linear local", null)]
    [InlineData("untiered ordinary local", null)]
    public void ADeclaredRootIsHeldAtItsKeyword(string root, string? expected)
    {
        var local = root switch
        {
            "borrowed ref parameter" => Bound(Parameter("s", f.Engine, OwnershipKind.Borrowed, isRef: true)),
            "borrowed parameter" => Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed)),
            "frozen local" => Local("v", f.Engine, OwnershipKind.Frozen),
            "readonly ref parameter" => Bound(new Parameter("r", f.Engine, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted))),
            "readonly ref local" => new LocalVariable("r", f.Engine) { IsRef = true, IsReadonly = true },
            "owned parameter" => Bound(Parameter("o", f.Engine, OwnershipKind.Owned)),
            "owned local" => Local("o", f.Engine, OwnershipKind.Owned),
            "untiered linear local" => Local("t", f.Ticket),
            "bare ref linear local" => new LocalVariable("t", f.Ticket) { IsRef = true },
            _ => Local("c", f.Counter),
        };

        Assert.Equal(expected is null ? null : Enum.Parse<RootTier>(expected), RootTiers.Of(local, LocalOwnership.Empty, new ThisTiers()));
    }

    [Theory]
    [InlineData(ThisTier.Owned, "Owned")]
    [InlineData(ThisTier.Borrowed, "Borrowed")]
    [InlineData(ThisTier.Frozen, "Frozen")]
    [InlineData(ThisTier.ReadonlyRef, "ReadonlyRef")]
    public void ThisIsHeldAtItsMembersTier(ThisTier tier, string expected)
    {
        var member = f.Body(f.Engine, "M", tier);
        var self = ThisPlaces.Root(member, member.Body!, new ThisTiers())!;

        Assert.Equal(Enum.Parse<RootTier>(expected), RootTiers.Of(self, LocalOwnership.Empty, new ThisTiers()));
    }

    [Fact]
    public void AConstructorHoldsThisBorrowed()
    {
        var constructor = new Constructor("Engine", f.Engine, [], DeclarationFragments.Public) { DeclaringType = f.Engine, Body = HandBuiltModel.Block() };
        var self = ThisPlaces.Root(constructor, constructor.Body!, new ThisTiers())!;

        Assert.Equal(RootTier.Borrowed, RootTiers.Of(self, LocalOwnership.Empty, new ThisTiers()));
    }
}