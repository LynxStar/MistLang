using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Whether a value is dropped at the end of its scope follows the type it is held as, so a class and its base must agree on
/// that obligation: a linear or relevant class is refused once over an affine, owned or ordinary base, and so is such a class
/// over a linear or relevant base, while two classes on the same side of it are admitted.
/// </summary>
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

        var found = fragment.Run(new DisciplineAnalyzer());

        Assert.Equal(refused ? ["MIST0573"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("linear", "owned", "Linear class 'D' cannot derive from owned class 'B': a value held as its base is not dropped at the end of its scope, so the drop it owes would never run.")]
    [InlineData("affine", "linear", "Affine class 'D' cannot derive from linear class 'B': a value of it is not dropped at the end of its scope, so the fields its base must drop would never be released.")]
    public void TheRefusalNamesBothDisciplinesAndWhatWouldLeak(string derived, string parent, string message)
    {
        var fragment = new DeclarationFragments();
        var baseType = fragment.Class("B");
        baseType.Modifiers = Modifiers(parent);
        var type = fragment.Class("D");
        type.Modifiers = Modifiers(derived);
        type.BaseType = baseType;

        Assert.Equal(message, Assert.Single(fragment.Run(new DisciplineAnalyzer())).Message);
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