using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
    [InlineData(false, true, OwnershipKind.Owned, true, "Malformed")]
    [InlineData(true, true, OwnershipKind.Owned, true, "Malformed")]
    [InlineData(false, true, OwnershipKind.Borrowed, true, "Malformed")]
    [InlineData(true, true, OwnershipKind.Borrowed, false, "Malformed")]
    public void EachParameterSpellingReadsAsItsTier(bool isReadonly, bool isRef, OwnershipKind ownership, bool refFirst, string expected)
    {
        var parameter = Parameter("p", f.Engine, isReadonly, isRef, ownership, refFirst);

        Assert.Equal(expected, WrittenTiers.Of(parameter, owner: null).Tier.ToString());
        Assert.Equal(ownership != OwnershipKind.Unrestricted, WrittenTiers.Of(parameter, owner: null).WritesKeyword);
    }

    [Fact]
    public void AnyRefOnAnOperatorParameterIsMalformed()
    {
        var parameter = Parameter("p", f.Engine, isReadonly: true, isRef: true, OwnershipKind.Unrestricted);
        var plus = new Operator(OperatorKind.Plus, f.Int32, [parameter], DeclarationFragments.Public with { IsStatic = true });

        Assert.Equal(Tier.Malformed, WrittenTiers.Of(parameter, plus).Tier);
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

    [Theory]
    [InlineData("owned Counter", OwnershipKind.Unrestricted)]
    [InlineData("frozen Counter parameter", OwnershipKind.Unrestricted)]
    [InlineData("ref frozen Engine parameter", OwnershipKind.Unrestricted)]
    [InlineData("owned Engine", OwnershipKind.Owned)]
    [InlineData("borrowed Engine parameter", OwnershipKind.Borrowed)]
    [InlineData("owned int", OwnershipKind.Owned)]
    [InlineData("promoted Counter", OwnershipKind.Owned)]
    public void ATierTheDeclarationRulesRefuseIsHonouredByNoRule(string local, OwnershipKind expected)
    {
        var variable = local switch
        {
            "owned Counter" => Written("c", f.Counter, OwnershipKind.Owned),
            "frozen Counter parameter" => Bound(Parameter("c", f.Counter, false, false, OwnershipKind.Frozen)),
            "ref frozen Engine parameter" => Bound(Parameter("e", f.Engine, false, true, OwnershipKind.Frozen, refFirst: true)),
            "owned Engine" => Written("e", f.Engine, OwnershipKind.Owned),
            "borrowed Engine parameter" => Bound(Parameter("e", f.Engine, false, false, OwnershipKind.Borrowed)),
            "owned int" => Written("n", f.Int32, OwnershipKind.Owned),
            _ => new LocalVariable("r", f.Counter) { Ownership = OwnershipKind.Owned },
        };

        Assert.Equal(expected, DeclarationTiers.Honoured(variable, f.Clones));
    }

    private static LocalVariable Written(string name, IMistType type, OwnershipKind ownership)
    {
        return new LocalVariable(name, type) { Ownership = ownership, WrittenOwnership = ownership };
    }

    private static LocalVariable Bound(Parameter parameter)
    {
        return new LocalVariable(parameter.Name, parameter.Type) { Ownership = parameter.Modifier.Ownership, IsRef = parameter.Modifier.IsRef, Parameter = parameter };
    }
}