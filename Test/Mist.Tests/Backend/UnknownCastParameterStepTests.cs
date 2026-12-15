using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class UnknownCastParameterStepTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "(value).Payload")]
    [InlineData(false, "(object?)(value)")]
    public void ExplicitCast_ConvertsTheOperandToUnknownBeforeCallingTheOperator(bool carried, string expected)
    {
        var (operand, called) = ConversionFrom(carried);
        var cast = new CastExpression(operand.Node, operand, called.Result, [called], called.Result);

        Assert.Equal(expected, CastLowering.Argument(cast, "value"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "(value).Payload")]
    [InlineData(false, "(object?)(value)")]
    public void BothCastFormsCallTheEmittedMethodWithThePayload(bool carried, string argument)
    {
        var (operand, called) = ConversionFrom(carried);
        var cast = new CastExpression(operand.Node, operand, called.Result, [called], called.Result);
        var conversion = new ImplicitConversionExpression(operand.Node, operand, called.Result, [called]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        CastOperatorEmitter.Emit(called.Operator, writer, diagnostics);

        Assert.StartsWith("public static Label __Implicit(object? value)", writer.ToString());
        Assert.Equal($"Label.__Implicit({argument})", BodyEmitter.Render(cast, diagnostics));
        Assert.Equal($"Label.__Implicit({argument})", BodyEmitter.Render(conversion, diagnostics));
    }

    private static (LocalReferenceExpression Operand, ConversionFunction Called) ConversionFrom(bool carried)
    {
        var number = new StructType("Int32", "Standard", new Scope(null), null, null);
        var source = new UnionType(carried
            ? [number, new ClassType("String", "Standard", new Scope(null), null, null)]
            : [number, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", source));
        var label = HandBuiltModel.Class("Label");
        var unknown = UnknownType.Instance;
        var called = new CastOperator(label, new Parameter("value", unknown), isImplicit: true,
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        { DeclaringType = label };
        label.CastOperatorsList.Add(called);

        return (operand, new ConversionFunction(called, unknown, label));
    }
}