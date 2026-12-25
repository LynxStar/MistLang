using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class TupleDisciplineDecisionTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("Property")]
    [InlineData("Indexer")]
    public void ASignatureCannotReturnATupleContainingARelevantValue(string kind)
    {
        var relevant = Declared("Relevant", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var type = new TupleType([f.Int32, relevant]);

        Assert.True(TupleDisciplineAnalyzer.Refuses(Site(Enum.Parse<SiteKind>(kind), type, Tier.None)));
    }

    [Theory]
    [InlineData("Parameter", true, true)]
    [InlineData("Return", true, true)]
    [InlineData("Field", true, false)]
    [InlineData("Parameter", false, false)]
    public void ADisciplinedTupleCannotAppearInACallableSignature(string kind, bool disciplined, bool refused)
    {
        var type = new TupleType([f.Int32, disciplined ? f.Token : f.Int32]);

        Assert.Equal(refused, TupleDisciplineAnalyzer.Refuses(Site(Enum.Parse<SiteKind>(kind), type, Tier.None)));
    }
}