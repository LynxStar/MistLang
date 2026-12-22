using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefLocalScopesTests
{
    private readonly FrameFragments frames = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAliasOfAForeachVariableIsScopedWhenItLaterNamesABodyLocal(bool startsFromVariable)
    {
        var variable = FrameFragments.Local("v", frames.Integer);
        var inner = FrameFragments.Local("y", frames.Integer);
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var (first, second) = startsFromVariable ? (variable, inner) : (inner, variable);
        var rebind = Rebind(alias, FrameFragments.Ref(second));
        var loop = new ForEachStatement(variable, FrameFragments.Ref(FrameFragments.Parameter("xs", frames.Array)), HandBuiltModel.Block(
            FrameFragments.Declare(inner, HandBuiltModel.Literal(frames.Integer, 1L)),
            FrameFragments.Declare(alias, FrameFragments.Ref(first)),
            rebind));

        var scopes = RefLocalScopes.Of(HandBuiltModel.Block(loop));

        Assert.False(scopes.OutlivesSource(rebind));
        Assert.Equal(startsFromVariable, scopes.RequiresScoped(alias));
    }

    private static RefRebindStatement Rebind(LocalVariable alias, Expression source)
    {
        return new RefRebindStatement(HandBuiltModel.Node(), FrameFragments.Ref(alias), source);
    }
}