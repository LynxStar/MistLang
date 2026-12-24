using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class CoalescedLambdaEmissionTests
{
    [Theory]
    [InlineData(false, "held ?? ((int x) => x)")]
    [InlineData(true, "(held ?? other) ?? ((int x) => x)")]
    public void ALambdaIsBracketedAsAFallback(bool chained, string expected)
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var x = new LocalVariable("x", built.Type("Int32"));
        var function = new FunctionType([x.Type], x.Type);
        var optional = new UnionType([function, built.Type("Void")]);
        var lambda = new LambdaExpression(node, [x], new LocalReferenceExpression(node, x), null, false, function);
        Expression left = chained ? new CoalesceExpression(node, Local("held", optional), Local("other", optional), optional) : Local("held", optional);

        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(new CoalesceExpression(node, left, lambda, function), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}