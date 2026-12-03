using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class UnionDisciplineDecisionTests
{
    private readonly LifetimeFragments f = new();

    private IMistType Text => f.Model.Type("String");

    private UnionType Optional(IMistType member)
    {
        return new UnionType([member, f.Void]);
    }

    [Fact]
    public void AUnionAnswersWithItsStrictestMember()
    {
        Assert.Equal(
            [SubstructuralDiscipline.Linear, SubstructuralDiscipline.Linear, SubstructuralDiscipline.Linear, SubstructuralDiscipline.Affine, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.None],
            new IMistType[]
            {
                new UnionType([f.Token, Text]),
                new UnionType([f.Once, f.Token]),
                new UnionType([f.Once, f.Shared]),
                Optional(f.Once),
                new UnionType([f.Shared, Text]),
                new UnionType([f.Plain, Text]),
            }.Select(OwnedTypes.DisciplineOf));
    }

    [Fact]
    public void AResultInspectionIsNoUnionOfMembers()
    {
        var inspection = new ResultModel().Inspection(f.Token, Text);

        Assert.Null(UnionMembers.Union(inspection));
        Assert.Null(UnionMembers.Of(inspection));
        Assert.NotNull(UnionMembers.Of(Optional(f.Token)));
    }

    [Fact]
    public void AConstrainedTypeParameterMemberCountsAsItsConstraint()
    {
        var box = HandBuiltModel.Class("ABox");
        var linear = new TypeParameter("T", 0, box.Scope, box);
        linear.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var open = new TypeParameter("U", 1, box.Scope, box);

        Assert.Equal(SubstructuralDiscipline.Linear, OwnedTypes.DisciplineOf(Optional(linear)));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnedTypes.DisciplineOf(Optional(linear))));
        Assert.Equal(SubstructuralDiscipline.None, OwnedTypes.DisciplineOf(Optional(open)));
    }

    [Fact]
    public void AUnionThatMayHoldATaskAwaits()
    {
        var task = f.Model.Interner.GetOrCreateConstructedType(Generic("Task<>"), [f.Int32]);

        Assert.True(TaskResult.Awaits(task));
        Assert.True(TaskResult.Awaits(Optional(task)));
        Assert.False(TaskResult.Awaits(Optional(f.Token)));
        Assert.False(TaskResult.IsValueTask(task));
        Assert.True(TaskResult.IsValueTask(f.Model.Interner.GetOrCreateConstructedType(Generic("ValueTask<>"), [f.Int32])));
    }

    [Fact]
    public void AResultInspectionKeepsItsPayloadReading()
    {
        var inspection = new ResultModel().Inspection(f.Token, Text);

        Assert.Equal(SubstructuralDiscipline.Linear, ResultTransfers.Discipline(inspection));
    }

    [Fact]
    public void TheFieldMatrixJudgesAUnionFieldByItsStrictestMember()
    {
        Assert.Null(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Linear, OwnedTypes.DisciplineOf(Optional(f.Token))));
        Assert.Null(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnedTypes.DisciplineOf(Optional(f.Once))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.None, OwnedTypes.DisciplineOf(Optional(f.Token))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Relevant, OwnedTypes.DisciplineOf(new UnionType([f.Token, Text]))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnedTypes.DisciplineOf(new UnionType([f.Once, f.Token]))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnedTypes.DisciplineOf(new UnionType([f.Once, f.Shared]))));
    }

    private ClassType Generic(string name)
    {
        var type = f.Model.Type(name);
        if(type.TypeParametersList.Count == 0)
        {
            _ = DeclarationFragments.Parameter(type, type.Scope, "TResult");
        }

        return type;
    }
}