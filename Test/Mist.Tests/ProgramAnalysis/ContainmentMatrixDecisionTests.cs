using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ContainmentMatrixDecisionTests
{
    [Theory]
    [InlineData(SubstructuralDiscipline.None, true)]
    [InlineData(SubstructuralDiscipline.Linear, true)]
    [InlineData(SubstructuralDiscipline.Affine, true)]
    [InlineData(SubstructuralDiscipline.Relevant, false)]
    public void ALinearContainerHoldsEveryDisciplineButRelevant(SubstructuralDiscipline held, bool admitted)
    {
        Assert.Equal(admitted, DisciplineAnalyzer.Reason(SubstructuralDiscipline.Linear, held) is null);
    }

    [Fact]
    public void AnUndroppedLinearTupleIsRefusedEvenInALinearContainer()
    {
        Assert.Equal(
            "nothing drops a tuple by its members, so its linear member would never be dropped",
            DisciplineAnalyzer.Reason(SubstructuralDiscipline.Linear, SubstructuralDiscipline.Linear, undroppedTuple: true));
    }

    [Theory]
    [InlineData(new[] { TypeParameterConstraintKind.Owned }, SubstructuralDiscipline.None)]
    [InlineData(new[] { TypeParameterConstraintKind.Owned, TypeParameterConstraintKind.Linear }, SubstructuralDiscipline.Linear)]
    [InlineData(new[] { TypeParameterConstraintKind.Affine, TypeParameterConstraintKind.Owned }, SubstructuralDiscipline.Affine)]
    [InlineData(new[] { TypeParameterConstraintKind.Relevant }, SubstructuralDiscipline.Relevant)]
    public void AnOwnedConstraintCountsAsUnrestrictedUnlessADisciplineIsNamed(TypeParameterConstraintKind[] kinds, SubstructuralDiscipline expected)
    {
        Assert.Equal(expected, OwnedTypes.DeclaredDiscipline(Parameter(kinds)));
    }

    [Fact]
    public void AParameterWithNoOwnershipOrDisciplineConstraintIsUnconstrained()
    {
        Assert.Null(OwnedTypes.DeclaredDiscipline(Parameter([TypeParameterConstraintKind.Class])));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Affine, SubstructuralDiscipline.Linear)]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Linear, null)]
    [InlineData(TypeParameterConstraintKind.Linear, SubstructuralDiscipline.Affine, SubstructuralDiscipline.Linear)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.Linear)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Linear, SubstructuralDiscipline.Relevant)]
    public void EveryDisciplineAllowedByTheBoundMustFitTheOwningField(
        TypeParameterConstraintKind bound, SubstructuralDiscipline container, SubstructuralDiscipline? refused)
    {
        Assert.Equal(refused, DisciplineAnalyzer.FieldRefusal(container, Parameter([bound]))?.Held);
    }

    [Theory]
    [InlineData("optional", SubstructuralDiscipline.Linear)]
    [InlineData("owning array", SubstructuralDiscipline.Linear)]
    [InlineData("borrowed array", null)]
    [InlineData("nominal argument", null)]
    public void AStoredValueCarriesItsObligationThroughItsStorageShape(string shape, SubstructuralDiscipline? refused)
    {
        var built = new HandBuiltModel();
        var parameter = Parameter([TypeParameterConstraintKind.Affine]);
        var optional = new UnionType([parameter, built.Type("Void")]);
        var size = new LiftedType(built.Type("Int32"), 1L);
        IMistType field = shape switch
        {
            "optional" => optional,
            "owning array" => new ConstructedType(built.Type("Array<,>"), [optional, size]),
            "borrowed array" => new ConstructedType(built.Type("Array<,>"),
                [new UnionType([QualifiedType.Create(parameter, OwnershipKind.Borrowed), built.Type("Void")]), size]),
            "nominal argument" => new ConstructedType(HandBuiltModel.Class("Marker<>"), [parameter]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.Equal(refused, DisciplineAnalyzer.FieldRefusal(SubstructuralDiscipline.Affine, field)?.Held);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, SubstructuralDiscipline.Linear)]
    public void OnlyTheProjectedSlotCanStrengthenTogetherWithItsOwner(bool sameSlot, SubstructuralDiscipline? expected)
    {
        var built = new HandBuiltModel();
        var projected = Parameter([TypeParameterConstraintKind.Affine]);
        var element = sameSlot ? projected : Parameter([TypeParameterConstraintKind.Affine]);
        var optional = new UnionType([element, built.Type("Void")]);
        var backing = new ConstructedType(built.Type("Array<,>"), [optional, new LiftedType(built.Type("Int32"), 2L)]);

        Assert.Equal(expected, DisciplineAnalyzer.FieldRefusal(SubstructuralDiscipline.Affine, backing, projected)?.Held);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Affine, true)]
    [InlineData(SubstructuralDiscipline.Linear, false)]
    public void AnAffineOwnerCanStoreAProjectedListOnlyWhenItsActualElementFits(SubstructuralDiscipline element, bool allowed)
    {
        var list = HandBuiltModel.Class("List<>");
        list.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Affine };
        var slot = DeclarationFragments.Parameter(list, list.Scope, "T");
        slot.ProjectedOwnership = OwnershipKind.Owned;
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        var page = HandBuiltModel.Class("Page");
        page.Modifiers = DeclarationFragments.Public with { Discipline = element };

        Assert.Equal(allowed, DisciplineAnalyzer.FieldRefusal(SubstructuralDiscipline.Affine, new ConstructedType(list, [page])) is null);
    }

    [Fact]
    public void OptionalOwningArrayRequiresABoundForItsElement()
    {
        var built = new HandBuiltModel();
        var parameter = Parameter([]);
        var element = new UnionType([parameter, built.Type("Void")]);
        var array = new ConstructedType(built.Type("Array<,>"), [element, new LiftedType(built.Type("Int32"), 1L)]);

        Assert.Same(parameter, DisciplineAnalyzer.UnconstrainedStorage(array));
        Assert.Null(DisciplineAnalyzer.UnconstrainedStorage(QualifiedType.Create(array, OwnershipKind.Borrowed)));
    }

    private static TypeParameter Parameter(TypeParameterConstraintKind[] kinds)
    {
        var holder = HandBuiltModel.Class("Holder");
        var t = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        foreach(var kind in kinds)
        {
            t.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return t;
    }
}