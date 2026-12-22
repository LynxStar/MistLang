using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class DeclarationTierDecisionTests
{
    private readonly DeclarationTierFragments f = new();

    public static TheoryData<string, string, string> OrdinaryTiers
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach(var tier in new[] { "Owned", "Borrowed", "SlotBorrow", "Frozen" })
            {
                foreach(var shape in new[] { "class", "interface", "func", "array", "type-parameter" })
                {
                    foreach(var kind in new[] { "Local", "Parameter", "Return", "This", "ConstructorResult" })
                    {
                        data.Add(tier, shape, kind);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(OrdinaryTiers))]
    public void TierOnAnOrdinaryTypeIsRefused(string tier, string shape, string kind)
    {
        Assert.Equal(TierFault.TierOnOrdinaryType, DeclarationTiers.Judge(Site(K(kind), f.Of(shape), T(tier)), f.Clones));
    }

    [Theory]
    [InlineData("Field", "class")]
    [InlineData("Property", "class")]
    [InlineData("Property", "interface")]
    [InlineData("Indexer", "array")]
    [InlineData("CastResult", "class")]
    public void OwnedOnAnOrdinaryFieldPropertyIndexerOrCastIsATierOnAnOrdinaryType(string kind, string shape)
    {
        Assert.Equal(TierFault.TierOnOrdinaryType, DeclarationTiers.Judge(Site(K(kind), f.Of(shape), Tier.Owned), f.Clones));
    }

    [Theory]
    [InlineData("ReadonlyRef", "Parameter")]
    [InlineData("Ref", "Parameter")]
    [InlineData("ReadonlyRef", "Local")]
    [InlineData("Ref", "Local")]
    [InlineData("ReadonlyRef", "This")]
    [InlineData("None", "Parameter")]
    [InlineData("None", "Return")]
    public void ReadonlyRefRefAndNoTierOnAnOrdinaryTypeAreAdmitted(string tier, string kind)
    {
        Assert.Null(DeclarationTiers.Judge(Site(K(kind), f.Counter, T(tier)), f.Clones));
    }

    [Theory]
    [InlineData("engine", "Owned")]
    [InlineData("engine", "Borrowed")]
    [InlineData("engine", "SlotBorrow")]
    [InlineData("engine", "Frozen")]
    [InlineData("engine", "ReadonlyRef")]
    [InlineData("token", "Owned")]
    [InlineData("owned-parameter", "Borrowed")]
    [InlineData("int", "Owned")]
    [InlineData("int", "Frozen")]
    public void EveryTierOnAnOwnedTypeIsAdmitted(string shape, string tier)
    {
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Parameter, f.Of(shape), T(tier)), f.Clones));
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Local, f.Of(shape), T(tier)), f.Clones));
    }

    [Theory]
    [InlineData("optional", "Borrowed")]
    [InlineData("optional", "Frozen")]
    [InlineData("optional", "None")]
    [InlineData("tuple", "Borrowed")]
    [InlineData("tuple", "None")]
    public void ATierIsAllowedAndNotRequiredOnALendableComposite(string shape, string tier)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        IMistType type = shape == "optional"
            ? new UnionType([gauge, new StructType("Void", "Standard", new Scope(null), null, null)])
            : new TupleType([gauge, f.Counter]);

        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Parameter, type, T(tier)), f.Clones));
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Local, type, T(tier)), f.Clones));
    }

    [Theory]
    [InlineData("None", "Parameter")]
    [InlineData("Ref", "Parameter")]
    [InlineData("RefWithSpecifier", "Parameter")]
    [InlineData("None", "OperatorParameter")]
    public void AnUntieredBareRefOrRefFrozenOwnedValueParameterNeedsATier(string tier, string kind)
    {
        foreach(var shape in new[] { "engine", "token", "owned-parameter", "linear-parameter" })
        {
            Assert.Equal(TierFault.ParameterNeedsTier, DeclarationTiers.Judge(Site(K(kind), f.Of(shape), T(tier)), f.Clones));
        }
    }

    [Fact]
    public void ARefFrozenOrdinaryParameterIsATierOnAnOrdinaryType()
    {
        Assert.Equal(TierFault.TierOnOrdinaryType, DeclarationTiers.Judge(Site(SiteKind.Parameter, f.Counter, Tier.RefWithSpecifier), f.Clones));
    }

    [Theory]
    [InlineData("Owned")]
    [InlineData("Borrowed")]
    [InlineData("SlotBorrow")]
    [InlineData("Frozen")]
    [InlineData("ReadonlyRef")]
    public void EachOfTheFiveTiersSatisfiesAParameter(string tier)
    {
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Parameter, f.Engine, T(tier)), f.Clones));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("class")]
    [InlineData("interface")]
    [InlineData("type-parameter")]
    public void CopyableAndOrdinaryParametersAndResultsNeedNoTier(string shape)
    {
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Parameter, f.Of(shape), Tier.None), f.Clones));
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Return, f.Of(shape), Tier.None), f.Clones));
    }

    [Fact]
    public void AnOperatorParameterNamesTheThreeTiersAnOperatorTakes()
    {
        Assert.Equal("'owned', 'borrowed' or 'frozen'", DeclarationTiers.ValidTiers(SiteKind.OperatorParameter));
        Assert.Equal("'owned', 'borrowed', 'borrowed ref', 'frozen' or 'readonly ref'", DeclarationTiers.ValidTiers(SiteKind.Parameter));
    }

    [Theory]
    [InlineData("None", "Return", "ResultNotOwned")]
    [InlineData("Borrowed", "Return", "ResultNotOwned")]
    [InlineData("Frozen", "Return", "ResultNotOwned")]
    [InlineData("Owned", "Return", null)]
    public void AnOwnedValueResultMustBeOwned(string tier, string kind, string? expected)
    {
        foreach(var shape in new[] { "token", "owned-parameter", "linear-parameter" })
        {
            Assert.Equal(expected, DeclarationTiers.Judge(Site(K(kind), f.Of(shape), T(tier)), f.Clones)?.ToString());
        }
    }

    [Fact]
    public void AnAsyncResultIsNotJudgedHere()
    {
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Return, f.Engine, T("None"), isAsync: true), f.Clones));
    }

    [Theory]
    [InlineData("Ref")]
    [InlineData("ReadonlyRef")]
    public void ARefReturnOfAnOwnedValueIsRefused(string tier)
    {
        Assert.Equal(TierFault.RefReturnOfOwnedValue, DeclarationTiers.Judge(Site(SiteKind.Return, f.Engine, T(tier)), f.Clones));
        Assert.Null(DeclarationTiers.Judge(Site(SiteKind.Return, f.Int32, T(tier)), f.Clones));
    }

    [Theory]
    [InlineData("Property")]
    [InlineData("Indexer")]
    [InlineData("IndexerParameter")]
    [InlineData("LocalFunctionResult")]
    [InlineData("LambdaParameter")]
    [InlineData("OperatorResult")]
    [InlineData("CastResult")]
    public void AMemberWithNoTierPositionCannotTakeOrGiveAnOwnedValue(string kind)
    {
        Assert.Equal(TierFault.NoTierPosition, DeclarationTiers.Judge(Site(K(kind), f.Engine, Tier.None), f.Clones));
        Assert.Equal(TierFault.NoTierPosition, DeclarationTiers.Judge(Site(K(kind), f.Token, Tier.None), f.Clones));
        Assert.Null(DeclarationTiers.Judge(Site(K(kind), f.Int32, Tier.None), f.Clones));
        Assert.Null(DeclarationTiers.Judge(Site(K(kind), f.Counter, Tier.None), f.Clones));
    }

    [Theory]
    [InlineData("LocalFunctionResult")]
    [InlineData("OperatorResult")]
    [InlineData("CastResult")]
    public void AnOwnedLocalFunctionOrOperatorResultHasNoTierPosition(string kind)
    {
        Assert.Equal(TierFault.NoTierPosition, DeclarationTiers.Judge(Site(K(kind), f.Engine, Tier.Owned), f.Clones));
    }

    [Theory]
    [InlineData("Property")]
    [InlineData("Indexer")]
    public void AnOwnedCopyablePropertyOrIndexerIsAdmitted(string kind)
    {
        Assert.Null(DeclarationTiers.Judge(Site(K(kind), f.Int32, Tier.Owned), f.Clones));
    }

    [Theory]
    [InlineData("engine", "Borrowed")]
    [InlineData("engine", "Frozen")]
    [InlineData("class", "Borrowed")]
    [InlineData("int", "Frozen")]
    public void ALeaseFieldIsRefusedOnEveryType(string shape, string tier)
    {
        Assert.Equal(TierFault.LeaseField, DeclarationTiers.Judge(Site(SiteKind.Field, f.Of(shape), T(tier)), f.Clones));
        Assert.Equal(TierFault.LeaseField, DeclarationTiers.Judge(Site(SiteKind.StaticField, f.Of(shape), T(tier)), f.Clones));
    }

    private static Tier T(string tier)
    {
        return Enum.Parse<Tier>(tier);
    }

    private static SiteKind K(string kind)
    {
        return Enum.Parse<SiteKind>(kind);
    }
}