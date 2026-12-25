using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OwnedJudgmentAgreementTests
{
    private readonly OwnedTypeArgumentShapes s = new();

    [Theory]
    [InlineData("int", true)]
    [InlineData("optional-int", true)]
    [InlineData("ordinary-class", true)]
    [InlineData("relevant-class", true)]
    [InlineData("int-and-list", true)]
    [InlineData("engine", false)]
    [InlineData("affine", false)]
    [InlineData("token", false)]
    [InlineData("optional-token", false)]
    [InlineData("engine-tuple", false)]
    [InlineData("owned-parameter", false)]
    public void AReadMayLeaveOnlyACopyableOrAliasableValueInPlace(string shape, bool allowed)
    {
        var element = s.Of(shape);
        var expected = allowed ? StoredRead.CopyOrAlias : StoredRead.Move;
        Assert.Equal(expected, OwnedTypes.ReadOf(element, s.Clones));
        Assert.Equal(expected, OwnedTypes.ArrayRead(s.ArrayOf(element), s.Clones));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.ReadonlyRef, false)]
    public void ACopyableReferentDoesNotMakeItsLoanAnOrdinaryValue(OwnershipKind qualification, bool allowed)
    {
        var element = QualifiedType.Create(s.Text, qualification);
        var optional = new UnionType([element, s.Void]);

        Assert.Equal(allowed ? StoredRead.CopyOrAlias : StoredRead.Lease, OwnedTypes.ReadOf(optional, s.Clones));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionCannotHideALeaseBehindAnOwnedAlternative(bool first)
    {
        var loan = QualifiedType.Create(s.Engine, OwnershipKind.Borrowed);
        var mixed = new UnionType(first ? [loan, s.Token] : [s.Token, loan]);

        Assert.Equal(StoredRead.Lease, OwnedTypes.ArrayRead(s.ArrayOf(mixed), s.Clones));
    }

    [Theory]
    [InlineData("engine", true)]
    [InlineData("unmodified-subclass", true)]
    [InlineData("newtype-of-engine", true)]
    [InlineData("token", true)]
    [InlineData("int", true)]
    [InlineData("string", true)]
    [InlineData("optional-int", true)]
    [InlineData("optional-engine", true)]
    [InlineData("optional-token", true)]
    [InlineData("engine-tuple", true)]
    [InlineData("engine-and-list", true)]
    [InlineData("optional-engine-or-list", true)]
    [InlineData("optional-pending", true)]
    [InlineData("owned-parameter", true)]
    [InlineData("linear-parameter", true)]
    [InlineData("alias-placeholder", true)]
    [InlineData("newtype-placeholder", true)]
    [InlineData("error", true)]
    [InlineData("spread-of-engine", true)]
    [InlineData("list", false)]
    [InlineData("optional-list", false)]
    [InlineData("int-and-list", false)]
    [InlineData("ordinary-class", false)]
    [InlineData("relevant-class", false)]
    [InlineData("function", false)]
    [InlineData("array", false)]
    [InlineData("spread-of-list", false)]
    [InlineData("unconstrained-parameter", false)]
    [InlineData("relevant-parameter", false)]
    [InlineData("shelf-parameter", false)]
    [InlineData("unknown", false)]
    public void AnOwnedTypeMayHoldOnlyAHoldableType(string shape, bool holdable)
    {
        Assert.Equal(holdable, OwnedTypes.Holdable(s.Of(shape), s.Clones));
    }

    [Theory]
    [InlineData("optional-token", SubstructuralDiscipline.Linear)]
    [InlineData("optional-affine", SubstructuralDiscipline.Affine)]
    [InlineData("optional-relevant", SubstructuralDiscipline.Relevant)]
    [InlineData("affine-or-relevant", SubstructuralDiscipline.Linear)]
    [InlineData("token-or-affine", SubstructuralDiscipline.Linear)]
    [InlineData("optional-linear-parameter", SubstructuralDiscipline.Linear)]
    [InlineData("optional-engine", SubstructuralDiscipline.None)]
    [InlineData("optional-int", SubstructuralDiscipline.None)]
    public void AUnionsDisciplineIsTheStrictestOfItsMembers(string shape, SubstructuralDiscipline expected)
    {
        var union = shape switch
        {
            "optional-affine" => new UnionType([s.Of("affine"), s.Void]),
            "optional-relevant" => new UnionType([s.Of("relevant-class"), s.Void]),
            "token-or-affine" => new UnionType([s.Token, s.Of("affine")]),
            "optional-linear-parameter" => new UnionType([s.Of("linear-parameter"), s.Void]),
            _ => s.Of(shape),
        };

        Assert.Equal(expected, OwnedTypes.DisciplineOf(union));
    }

    [Theory]
    [InlineData("int-and-token", SubstructuralDiscipline.Linear, true)]
    [InlineData("int-and-relevant", SubstructuralDiscipline.Relevant, true)]
    [InlineData("optional-int-and-token", SubstructuralDiscipline.Linear, true)]
    [InlineData("engine-tuple", SubstructuralDiscipline.None, false)]
    [InlineData("optional-token", SubstructuralDiscipline.Linear, false)]
    public void ATupleWithADisciplinedMemberIsUndropped(string shape, SubstructuralDiscipline declared, bool undropped)
    {
        var type = s.Of(shape);

        Assert.Equal(declared, OwnedTypes.DisciplineOf(type));
        Assert.Equal(undropped, OwnedTypes.UndroppedTuple(type));
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("newtype-of-engine")]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("optional-int")]
    [InlineData("optional-engine")]
    [InlineData("owned-parameter")]
    [InlineData("error")]
    [InlineData("spread-of-engine")]
    public void AdmitsHoldableFieldTypes(string shape)
    {
        Assert.Null(OwnedFieldTypes.WhyRefused(s.Of(shape), s.Clones));
    }

    [Theory]
    [InlineData("optional-engine")]
    [InlineData("optional-int")]
    public void AnOptionalOfAnUndisciplinedTypeHasNoTransferDiscipline(string shape)
    {
        Assert.Equal(SubstructuralDiscipline.None, ResultTransfers.Discipline(s.Of(shape)));
    }

    [Theory]
    [InlineData("int-and-token", SubstructuralDiscipline.Linear, true)]
    [InlineData("int-and-relevant", SubstructuralDiscipline.Relevant, true)]
    [InlineData("optional-int-and-token", SubstructuralDiscipline.Linear, true)]
    [InlineData("engine-tuple", SubstructuralDiscipline.None, false)]
    public void TheTransferDisciplineDiffersForAnUndroppedTuple(string shape, SubstructuralDiscipline declared, bool undropped)
    {
        var type = s.Of(shape);

        Assert.Equal(undropped, ResultTransfers.Discipline(type) != declared);
    }
}