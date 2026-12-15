using Mist.ProgramAnalysis.Rules;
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
        Assert.Equal(expected, DisciplineAnalyzer.Constrained(Parameter(kinds)));
    }

    [Fact]
    public void AParameterWithNoOwnershipOrDisciplineConstraintIsUnconstrained()
    {
        Assert.Null(DisciplineAnalyzer.Constrained(Parameter([TypeParameterConstraintKind.Class])));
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