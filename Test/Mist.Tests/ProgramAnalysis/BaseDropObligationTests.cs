using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class BaseDropObligationTests
{
    [Theory]
    [InlineData("linear", "owned", true)]
    [InlineData("relevant", "ordinary", true)]
    [InlineData("linear", "affine", true)]
    [InlineData("affine", "linear", true)]
    [InlineData("owned", "linear", true)]
    [InlineData("ordinary", "relevant", true)]
    [InlineData("linear", "linear", false)]
    [InlineData("relevant", "linear", false)]
    [InlineData("affine", "owned", false)]
    [InlineData("owned", "owned", false)]
    [InlineData("ordinary", "ordinary", false)]
    public void AClassWhoseDropObligationDiffersFromItsBasesIsRefusedOnce(string derived, string parent, bool refused)
    {
        var fragment = new DeclarationFragments();
        var baseType = fragment.Class("B");
        baseType.Modifiers = Modifiers(parent);
        var type = fragment.Class("D");
        type.Modifiers = Modifiers(derived);
        type.BaseType = baseType;

        Assert.Same(refused ? baseType : null, DisciplineAnalyzer.ObligationDiffers(type, baseType));
    }

    private static MemberModifiers Modifiers(string kind)
    {
        return kind switch
        {
            "linear" => DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear },
            "relevant" => DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Relevant },
            "affine" => DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Affine },
            "owned" => DeclarationFragments.Public with { IsOwned = true },
            _ => DeclarationFragments.Public,
        };
    }
}