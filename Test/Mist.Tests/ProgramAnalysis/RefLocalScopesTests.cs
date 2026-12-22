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

    [Theory]
    [InlineData("parameter", false, false)]
    [InlineData("outer stack", true, false)]
    [InlineData("inner stack", true, true)]
    public void AnElementOfASliceLivesAsLongAsTheSlicedSpan(string backing, bool scoped, bool outlives)
    {
        var parameter = FrameFragments.Parameter("d", frames.Span);
        var stack = FrameFragments.Local("s", frames.Span);
        var slice = FrameFragments.Local("t", frames.Span);
        var sliced = backing == "parameter" ? parameter : stack;
        var allocation = FrameFragments.Declare(stack, frames.Stackalloc());
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var rebind = Rebind(alias, frames.Element(FrameFragments.Ref(slice)));
        var view = FrameFragments.Declare(slice, Slice(FrameFragments.Ref(sliced)));
        var declaration = AliasOfCallerStorage(alias);
        var body = backing == "inner stack"
            ? HandBuiltModel.Block(declaration, HandBuiltModel.Block(allocation, view, rebind))
            : HandBuiltModel.Block(declaration, allocation, HandBuiltModel.Block(view, rebind));

        var scopes = RefLocalScopes.Of(body);

        Assert.Equal(outlives, scopes.OutlivesSource(rebind));
        Assert.Equal(scoped && !outlives, scopes.RequiresScoped(alias));
    }

    private LocalDeclarationStatement AliasOfCallerStorage(LocalVariable alias)
    {
        return FrameFragments.Declare(alias, FrameFragments.Ref(FrameFragments.Parameter("p", frames.Integer, byRef: true)));
    }

    private IndexExpression Slice(Expression span)
    {
        var range = new RangeExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(frames.Integer, 0L), HandBuiltModel.Literal(frames.Integer, 1L), frames.Integer);
        return new IndexExpression(HandBuiltModel.Node(), span, range, frames.Span);
    }

    private static RefRebindStatement Rebind(LocalVariable alias, Expression source)
    {
        return new RefRebindStatement(HandBuiltModel.Node(), FrameFragments.Ref(alias), source);
    }
}