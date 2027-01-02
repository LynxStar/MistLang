using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ConcreteTypePlanTests
{
    [Theory]
    [InlineData(null, OwnershipKind.Owned, false, false, TypeParameterConstraintKind.Affine)]
    [InlineData(null, OwnershipKind.Owned, false, true, TypeParameterConstraintKind.Owned)]
    [InlineData(null, OwnershipKind.Unrestricted, false, false, TypeParameterConstraintKind.Relevant)]
    [InlineData(null, OwnershipKind.Unrestricted, true, true, null)]
    [InlineData(SubstructuralDiscipline.Relevant, OwnershipKind.Owned, false, false, TypeParameterConstraintKind.Linear)]
    [InlineData(SubstructuralDiscipline.Relevant, OwnershipKind.Unrestricted, false, false, TypeParameterConstraintKind.Relevant)]
    [InlineData(SubstructuralDiscipline.Relevant, OwnershipKind.Owned, false, true, TypeParameterConstraintKind.Owned)]
    [InlineData(SubstructuralDiscipline.None, OwnershipKind.Owned, false, false, null)]
    [InlineData(SubstructuralDiscipline.Linear, OwnershipKind.Owned, false, true, null)]
    public void OnlyAnOpenOrRelevantBoundIsReadAgainForTheProjection(SubstructuralDiscipline? bound, OwnershipKind mode,
        bool ordinary, bool undisciplined, TypeParameterConstraintKind? expected)
    {
        Assert.Equal(expected, DisciplineProjection.Reading(bound, mode, ordinary, undisciplined));
    }

    [Theory]
    [InlineData("own parameter", true)]
    [InlineData("foreign parameter", false)]
    [InlineData("projection of an own parameter", true)]
    [InlineData("projection of a foreign parameter", false)]
    [InlineData("closed type", false)]
    public void ACloneKeepsADisciplineSlotOnlyWhereItDeclaresTheOrigin(string argument, bool kept)
    {
        var clone = HandBuiltModel.Class("Copy<>");
        var own = new TypeParameter("U", 0, clone.Scope, clone);
        clone.TypeParametersList.Add(own);
        var foreign = new TypeParameter("U", 0, clone.Scope, null);
        IMistType page = HandBuiltModel.Class("Page");
        var (element, origin) = argument switch
        {
            "own parameter" => ((IMistType)own, (ITypeParameter?)null),
            "foreign parameter" => (foreign, own),
            "projection of an own parameter" => (page, own),
            "projection of a foreign parameter" => (page, foreign),
            _ => (page, null),
        };

        Assert.Same(kept ? own : null, ConcreteDeclaration.CloneSlot(element, origin, clone.TypeParametersList));
    }

    [Theory]
    [InlineData("owned", OwnershipKind.Owned)]
    [InlineData("borrowed", OwnershipKind.Borrowed)]
    [InlineData("frozen", OwnershipKind.Frozen)]
    [InlineData("ref", OwnershipKind.Unrestricted)]
    public void AFieldKeepsItsWrittenTierAndInitializer(string specifier, OwnershipKind expected)
    {
        var node = ParsedSyntax.Parse("Int32 held = 1;", MistParser.WithPositions.ParseFieldDeclaration);
        node.OwnershipSpecifier = ParsedSyntax.Parse(specifier, MistParser.WithPositions.ParseOwnershipSpecifier);

        var plan = new FieldPlan(node, default);

        Assert.Equal(expected, plan.Ownership);
        Assert.Same(node.Initializer, plan.Initializer);
    }
}