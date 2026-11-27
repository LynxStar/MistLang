using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
            }.Select(OwnershipAnalyzer.Substructural));
    }

    [Fact]
    public void AnOptionalOfALinearValueIsTrackedAsTheValueIs()
    {
        Assert.True(LocalLifetimes.IsTracked(Optional(f.Token)));
        Assert.True(LocalLifetimes.IsTracked(new UnionType([f.Token, Text])));
        Assert.False(LocalLifetimes.IsScoped(Optional(f.Token)));
    }

    /// <summary>
    /// A union that may hold a linear value is tracked, and is never also scoped, even when its other
    /// member is affine: the scope-exit drop it owes decides its lifetime.
    /// </summary>
    [Fact]
    public void AnAffineMemberMakesTheUnionScopedOnlyWhenNoMemberIsLinear()
    {
        Assert.True(LocalLifetimes.IsScoped(new UnionType([f.Once, Text])));
        Assert.False(LocalLifetimes.IsScoped(new UnionType([f.Once, f.Token])));
        Assert.True(LocalLifetimes.IsTracked(new UnionType([f.Once, f.Token])));
        Assert.False(LocalLifetimes.IsScoped(new UnionType([f.Once, f.Shared])));
        Assert.True(LocalLifetimes.IsTracked(new UnionType([f.Once, f.Shared])));
    }

    [Fact]
    public void AUnionOfMembersWithNoDisciplineIsNeitherTrackedNorScoped()
    {
        var plain = new UnionType([f.Plain, Text]);

        Assert.False(LocalLifetimes.IsTracked(plain));
        Assert.False(LocalLifetimes.IsScoped(plain));
        Assert.False(LocalLifetimes.IsTracked(new UnionType([f.Shared, Text])));
    }

    [Fact]
    public void AResultInspectionKeepsItsPayloadReading()
    {
        var inspection = new ResultModel().Inspection(f.Token, Text);

        Assert.Equal(SubstructuralDiscipline.Linear, ResultTransfers.Discipline(inspection));
        Assert.True(LocalLifetimes.IsTracked(inspection));
    }

    [Fact]
    public void TheFieldMatrixJudgesAUnionFieldByItsStrictestMember()
    {
        Assert.Null(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Linear, OwnershipAnalyzer.Substructural(Optional(f.Token))));
        Assert.Null(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnershipAnalyzer.Substructural(Optional(f.Once))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.None, OwnershipAnalyzer.Substructural(Optional(f.Token))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Relevant, OwnershipAnalyzer.Substructural(new UnionType([f.Token, Text]))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnershipAnalyzer.Substructural(new UnionType([f.Once, f.Token]))));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnershipAnalyzer.Substructural(new UnionType([f.Once, f.Shared]))));
    }

    [Fact]
    public void AConstrainedTypeParameterMemberCountsAsItsConstraint()
    {
        var box = HandBuiltModel.Class("ABox");
        var linear = new TypeParameter("T", 0, box.Scope, box);
        linear.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var open = new TypeParameter("U", 1, box.Scope, box);

        Assert.Equal(SubstructuralDiscipline.Linear, OwnershipAnalyzer.Substructural(Optional(linear)));
        Assert.NotNull(DisciplineAnalyzer.Reason(SubstructuralDiscipline.Affine, OwnershipAnalyzer.Substructural(Optional(linear))));
        Assert.Equal(SubstructuralDiscipline.None, OwnershipAnalyzer.Substructural(Optional(open)));
    }

    [Fact]
    public void PurityReadsTheDropOfAUnionFieldInASynthesizedDrop()
    {
        var pocket = Droppable("Pocket", SubstructuralDiscipline.Linear, declaresDrop: false);
        pocket.FieldsList.Add(new Field("Slot", Optional(f.Token), OwnershipKind.Owned, default) { DeclaringType = pocket });

        Assert.Equal([f.Token.MethodsList.Single(method => method.Name == "Drop")], PurityJudge.Drops(pocket, awaitable: false).Select(drop => drop.Drop));
    }

    [Fact]
    public void AnArrayRefusesAUnionThatMayHoldALinearValue()
    {
        Assert.Equal("MIST0458", OwnedTypeArguments.Element(Optional(f.Token), ElementPosition.ArrayElement, new CloneDerivation([]))?.Descriptor.Number.Value);
        Assert.Null(OwnedTypeArguments.Element(new UnionType([f.Plain, Text]), ElementPosition.ArrayElement, new CloneDerivation([])));
    }

    [Fact]
    public void AnOwnedBindingOfAUnionIsNotRefusedForItsMembersDiscipline()
    {
        Assert.Null(DisciplineAnalyzer.OwnedBindingRefused(new UnionType([f.Token, Text])));
        Assert.Null(DisciplineAnalyzer.OwnedBindingRefused(Optional(f.Once)));
        Assert.Equal(SubstructuralDiscipline.Linear, DisciplineAnalyzer.OwnedBindingRefused(f.Token));
    }

    [Fact]
    public void PurityReadsTheDropOfEveryMemberAUnionCanRelease()
    {
        var ticket = Droppable("Ticket", SubstructuralDiscipline.Linear);

        Assert.Equal(
            [f.Token.MethodsList.Single(method => method.Name == "Drop"), ticket.MethodsList.Single(method => method.Name == "Drop")],
            PurityJudge.Drops(new UnionType([f.Token, ticket, Text]), awaitable: false).Select(drop => drop.Drop));
        Assert.Empty(PurityJudge.Drops(new UnionType([Text, f.Void]), awaitable: false));
    }

    private ClassType Droppable(string name, SubstructuralDiscipline discipline, bool declaresDrop = true)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Discipline = discipline };

        if(declaresDrop)
        {
            type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        }

        return type;
    }
}