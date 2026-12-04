using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class DiscardedLifetimePlanTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("class", SubstructuralDiscipline.Linear, true)]
    [InlineData("struct", SubstructuralDiscipline.Linear, true)]
    [InlineData("class", SubstructuralDiscipline.Relevant, true)]
    [InlineData("class", SubstructuralDiscipline.Affine, false)]
    [InlineData("class", SubstructuralDiscipline.None, false)]
    public void ADiscardedReplaceEndsOnlyValuesThatOweRelease(string shape, SubstructuralDiscipline discipline, bool releases)
    {
        var type = f.DisciplinedValue(shape, discipline);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot", type)), Fresh(type), type);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(Run(replace));

        Assert.Equal(releases, plan.EndsAtStatement(replace));
    }

    [Fact]
    public void ADiscardedFreshCallUsesTheSameStatementRelease()
    {
        var make = new Method("Make", f.Token, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var call = f.Call(make);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(Run(call));

        Assert.True(plan.EndsAtStatement(call));
    }

    [Theory]
    [InlineData("return")]
    [InlineData("initializer")]
    [InlineData("argument")]
    public void AUsedReplaceDoesNotEndItsResult(string use)
    {
        var local = f.Local("slot", f.Token);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(local), f.New(1), f.Token);
        var take = f.Function("Take", HandBuiltModel.Block(), Owned("value", f.Token));
        var statement = use switch
        {
            "return" => (Statement)Return(replace),
            "initializer" => Declare(f.Local("kept", f.Token), replace),
            _ => Run(f.Call(take, replace)),
        };
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.DiscardAt(statement);

        Assert.False(plan.EndsAtStatement(replace));
    }
}