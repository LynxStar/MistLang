using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class ResultPayloadMatchTests
{
    private readonly StoreFragments f = new();
    private readonly ResultModel results = new();
    private readonly UsesFragments u;

    public ResultPayloadMatchTests()
    {
        u = f.U;
        results.Definition.Modifiers = results.Definition.Modifiers with { IsOwned = true };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAMovingPayloadMatchConsumesTheWholeResult(bool moves)
    {
        var result = u.Local("r", results.Result(u.F.Engine, results.Text));
        var payload = u.Local("engine", u.F.Engine);
        var value = results.Value(UsesFragments.Ref(result));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, payload, u.F.Engine) { UnionInput = (UnionType)value.Type, MovesScrutinee = moves };
        var condition = new IsPatternExpression(HandBuiltModel.Node(), value, pattern, results.Boolean);

        Assert.Equal(moves ? [["r:Move"]] : [], f.Told(pattern, condition, FlowStepKind.Run));
    }

    [Fact]
    public void ANonmovingNameOverTheValueOfAFreshResultTakesTheResultAsANameOverATemporaryDoes()
    {
        var projected = new ResultModel(projected: true);
        projected.Definition.Modifiers = projected.Definition.Modifiers with { IsOwned = true };
        var made = UsesFragments.Call(u.Static("Make", projected.Result(u.F.Engine, projected.Text)), null);
        var payload = u.Local("engine", u.F.Engine);
        var value = projected.Value(made);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, payload, u.F.Engine) { UnionInput = (UnionType)value.Type };
        var condition = new IsPatternExpression(HandBuiltModel.Node(), value, pattern, projected.Boolean);

        Assert.Equal([["tmp:Move", "+engine"]], f.Told(pattern, condition, FlowStepKind.Bind));
    }

    [Fact]
    public void ANonmovingNameOverTheValueOfANamedResultIsLentFromIt()
    {
        var projected = new ResultModel(projected: true);
        projected.Definition.Modifiers = projected.Definition.Modifiers with { IsOwned = true };
        var result = u.Local("r", projected.Result(u.F.Engine, projected.Text));
        var payload = u.Local("engine", u.F.Engine);
        var value = projected.Value(UsesFragments.Ref(result));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, payload, u.F.Engine) { UnionInput = (UnionType)value.Type };
        var condition = new IsPatternExpression(HandBuiltModel.Node(), value, pattern, projected.Boolean);

        Assert.Equal([["r.Value:Borrow", "+engine"]], f.Told(pattern, condition, FlowStepKind.Bind));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APayloadArmTestingTheValueMemberOfAMixedSwitchMovesTheWholeResultOnlyWhenItMoves(bool moves)
    {
        var projected = new ResultModel(projected: true);
        projected.Definition.Modifiers = projected.Definition.Modifiers with { IsOwned = true };
        var result = u.Local("r", projected.Result(u.F.Engine, projected.Text));
        var payload = u.Local("engine", u.F.Engine);
        var value = projected.Value(UsesFragments.Ref(result));
        var inner = new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, payload, u.F.Engine) { UnionInput = (UnionType)value.Type, MovesScrutinee = moves };
        var member = new PropertySubpattern(HandBuiltModel.Node(), "Value", inner, value.Type, value.Member!);
        var whole = new PropertyPattern(HandBuiltModel.Node(), result.Type, [member]);
        var condition = new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(result), whole, projected.Boolean);

        Assert.Equal(moves ? [["r:Move"]] : [], f.Told(inner, condition, FlowStepKind.Run));
    }
}