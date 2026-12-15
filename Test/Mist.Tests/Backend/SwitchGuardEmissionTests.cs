using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SwitchGuardEmissionTests
{
    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("default", "!default(bool)")]
    [InlineData("cast", "((bool)(true))")]
    [InlineData("interpolated", "$\"a\" == \"a\"")]
    [InlineData("fallible", "n > 0")]
    public void UnionArmKeepsItsGuardAsARuntimeCondition(string kind, string condition)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var boolean = built.Type("Boolean");
        boolean.Modifiers = new() { IsIntrinsic = true };
        var text = built.Type("String");
        var union = new UnionType([integer, text]);
        var binding = new LocalVariable("n", integer);
        var node = HandBuiltModel.Node();
        var zero = HandBuiltModel.Literal(integer, 0);
        var truth = HandBuiltModel.Literal(boolean, true);
        Expression guard = kind switch
        {
            "true" => truth,
            "false" => HandBuiltModel.Literal(boolean, false),
            "default" => new UnaryExpression(node, UnaryOperatorKind.LogicalNot, new DefaultExpression(node, boolean), boolean),
            "cast" => new CastExpression(node, truth, boolean, [], boolean),
            "interpolated" => new BinaryExpression(node,
                new InterpolatedStringExpression(node, [new InterpolatedStringText("a")], text),
                BinaryOperatorKind.Equal, HandBuiltModel.Literal(text, "a"), boolean),
            "fallible" => new BinaryExpression(node, new LocalReferenceExpression(node, binding), BinaryOperatorKind.GreaterThan, zero, boolean),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var arm = new SwitchArm(node, new TypeTestPattern(node, integer, binding, constituent: integer), guard, zero);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        BodyEmitter.EmitArmHead(arm, union, union, writer, diagnostics);

        Assert.Equal($"{{ AsInt32OrNull: int n }} when new bool?(true).GetValueOrDefault() && {condition}", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}