using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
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

        Assert.Same(refused ? baseType : null, DisciplineAnalyzer.BaseRefusal(type, _ => ThisTier.Borrowed)?.Parent);
    }

    [Theory]
    [InlineData("affine", false)]
    [InlineData("linear", true)]
    public void AnAffineSubclassMustFitTheClosedBase(string element, bool refused)
    {
        var list = HandBuiltModel.Class("List<>");
        list.Modifiers = Modifiers("affine");
        var slot = DeclarationFragments.Parameter(list, list.Scope, "T");
        slot.ProjectedOwnership = OwnershipKind.Owned;
        var page = HandBuiltModel.Class("Page");
        page.Modifiers = Modifiers(element);
        var derived = HandBuiltModel.Class("Derived", new ConstructedType(list, [page]));
        derived.Modifiers = Modifiers("affine");

        Assert.Equal(refused, DisciplineAnalyzer.BaseRefusal(derived, _ => ThisTier.Owned) is not null);
    }

    [Theory]
    [InlineData("Drop", false, false, false, true)]
    [InlineData("Drop", false, false, true, false)]
    [InlineData("Drop", true, false, false, false)]
    [InlineData("Drop", false, true, false, false)]
    [InlineData("Read", false, false, false, false)]
    public void AffineSubclassChecksTheDropCallableThroughAnUnrestrictedBase(string name, bool isStatic, bool takesArgument, bool consumes, bool refused)
    {
        var fragment = new DeclarationFragments();
        var parent = HandBuiltModel.OwnedClass("Resource");
        var integer = fragment.Built.Type("Int32");
        parent.MethodsList.Add(new Method(name, integer, takesArgument ? [new Parameter("id", integer)] : [], DeclarationFragments.Public with { IsStatic = isStatic }) { DeclaringType = parent });
        var page = HandBuiltModel.Class("Page", parent);
        page.Modifiers = Modifiers("affine");
        _ = DeclarationFragments.Method(page, "Drop", integer);

        var result = DisciplineAnalyzer.BaseRefusal(page, _ => consumes ? ThisTier.Owned : ThisTier.Frozen);

        Assert.Same(refused ? parent : null, result?.Parent);
    }

    [Fact]
    public void AnIntermediateGenericBaseCannotHideAnAncestorThatPermitsRepeatedDrop()
    {
        var fragment = new DeclarationFragments();
        var ancestor = HandBuiltModel.OwnedClass("Resource");
        var integer = fragment.Built.Type("Int32");
        _ = DeclarationFragments.Method(ancestor, "Drop", integer);
        var middle = HandBuiltModel.Class("Buffer", ancestor);
        _ = DeclarationFragments.Parameter(middle, middle.Scope, "T");
        var page = HandBuiltModel.Class("Page");
        page.Modifiers = Modifiers("affine");
        page.BaseType = new ConstructedType(middle, [integer]);

        Assert.Same(middle, DisciplineAnalyzer.BaseRefusal(page, _ => ThisTier.Borrowed)?.Parent);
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