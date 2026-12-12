using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CastOperandEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("Double", "divide", "((double)(a / b))")]
    [InlineData("Int64", "multiply", "((long)(a * b))")]
    [InlineData("Int64", "negate", "((long)(-a))")]
    public void ACastsOperandIsParenthesized(string targetName, string operation, string expected)
    {
        var integer = model.Type("Int32");
        var target = model.Type(targetName);
        var node = HandBuiltModel.Node();
        var a = new LocalReferenceExpression(node, new LocalVariable("a", integer));
        var b = new LocalReferenceExpression(node, new LocalVariable("b", integer));
        Expression operand = operation switch
        {
            "divide" => new BinaryExpression(node, a, BinaryOperatorKind.Divide, b, integer),
            "multiply" => new BinaryExpression(node, a, BinaryOperatorKind.Multiply, b, integer),
            _ => new UnaryExpression(node, UnaryOperatorKind.Negate, a, integer),
        };

        Assert.Equal(expected, BodyEmitter.Render(new CastExpression(node, operand, target, [], target), new DiagnosticBag()));
    }

    [Fact]
    public void ANegativeLiteralIsParenthesizedUnderItsNewtypeCast()
    {
        var integer = model.Type("Int32");
        var target = HandBuiltModel.Struct("Age");
        target.CloneSource = integer;
        target.CloneSourceType = integer;
        target.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var conversion = new CastOperator(target, new Parameter("value", integer), isImplicit: false, default)
        {
            DeclaringType = target,
            CopiesClone = true,
        };
        var node = HandBuiltModel.Node();
        var operand = new UnaryExpression(node, UnaryOperatorKind.Negate, HandBuiltModel.Literal(integer, 5L), integer);
        var cast = new CastExpression(node, operand, target, [new ConversionFunction(conversion, integer, target)], target);

        Assert.Equal("((global::Probe.Age)(-5))", BodyEmitter.Render(cast, new DiagnosticBag()));
    }
}