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
}