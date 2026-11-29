using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    public void HoldableAndTheFieldRuleAreOneJudgment(string shape, bool holdable)
    {
        var type = s.Of(shape);

        Assert.Equal(holdable, OwnedTypes.Holdable(type, s.Clones));
        Assert.Equal(holdable, OwnedFieldTypes.WhyRefused(type, s.Clones) is null);
    }

    [Fact]
    public void AFieldTypeAnInstantiationIsRefusedWithinIsAlsoRefusedAsAFieldType()
    {
        var garage = new ClassType("Garage", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        Hold(garage, "Engines", s.ListOf(s.Engine));
        Hold(garage, "Counts", s.ListOf(s.Int32));
        Hold(garage, "Spares", s.ArrayOf(s.Engine));
        Hold(garage, "Bytes", s.ArrayOf(s.Int32));
        Hold(garage, "Either", new UnionType([s.Engine, s.ListOf(s.Engine)]));

        Assert.Equal(["Engines", "Counts", "Spares", "Bytes"], OwnedFieldTypes.Of(garage, s.Clones).Select(violation => violation.Slot.Name));
    }

    [Fact]
    public void ACompositeMemberAnInstantiationIsRefusedWithinIsAlsoRefusedAsAMember()
    {
        var counts = s.ListOf(s.Int32);
        var engines = s.ListOf(s.Engine);

        Assert.Same(engines, OwnedFieldTypes.CompositeRefusal(CompositeKind.Union, [s.Engine, engines], s.Clones)?.Member);
        Assert.Same(counts, OwnedFieldTypes.CompositeRefusal(CompositeKind.Tuple, [s.Engine, counts], s.Clones)?.Member);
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
    public void AUnionsDisciplineIsTheOneJoinItsLifetimesAndItsDeclarationsRead(string shape, SubstructuralDiscipline expected)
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
        Assert.Equal(expected, ResultTransfers.Discipline(union));
    }

    [Theory]
    [InlineData("int-and-token", SubstructuralDiscipline.Linear, true)]
    [InlineData("int-and-relevant", SubstructuralDiscipline.Relevant, true)]
    [InlineData("optional-int-and-token", SubstructuralDiscipline.Linear, true)]
    [InlineData("engine-tuple", SubstructuralDiscipline.None, false)]
    [InlineData("optional-token", SubstructuralDiscipline.Linear, false)]
    public void WhereTheLifetimesReadATupleAsNoDisciplineTheTupleIsRefusedWhereverItIsHeld(string shape, SubstructuralDiscipline declared, bool undropped)
    {
        var type = s.Of(shape);

        Assert.Equal(declared, OwnedTypes.DisciplineOf(type));
        Assert.Equal(undropped, OwnedTypes.UndroppedTuple(type));
        Assert.Equal(undropped, ResultTransfers.Discipline(type) != declared);
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
    }
}