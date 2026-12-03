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
    [InlineData("engine", true)]
    [InlineData("unmodified-subclass", true)]
    [InlineData("newtype-of-engine", true)]
    [InlineData("token", true)]
    [InlineData("int", true)]
    [InlineData("string", true)]
    [InlineData("optional-int", true)]
    [InlineData("optional-engine", true)]
    [InlineData("optional-token", true)]
    [InlineData("owned-parameter", true)]
    [InlineData("error", true)]
    [InlineData("spread-of-engine", true)]
    [InlineData("list", false)]
    [InlineData("optional-list", false)]
    [InlineData("int-and-list", false)]
    [InlineData("function", false)]
    [InlineData("array", false)]
    [InlineData("unconstrained-parameter", false)]
    [InlineData("relevant-parameter", false)]
    [InlineData("shelf-parameter", false)]
    public void TheFieldRuleAgreesWithHoldability(string shape, bool holdable)
    {
        var type = s.Of(shape);

        Assert.Equal(holdable, OwnedFieldTypes.WhyRefused(type, s.Clones) is null);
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