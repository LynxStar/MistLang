using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LocalReceiverLambdaEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType owner = HandBuiltModel.Struct("Counter");

    [Theory]
    [InlineData(false, "ref")]
    [InlineData(true, "ref")]
    [InlineData(false, "in")]
    public void DirectCalls_PassTheCurrentStructByLocation(bool restated, string passing)
    {
        var integer = model.Type("Int32");
        var contract = new AbstractType("ICounter", "Probe", null, null, null);
        MemberType declaring = restated ? contract : owner;
        var member = new Method("Read", integer, [new Parameter("value", integer)], new MemberModifiers { IsReadonly = true }) { DeclaringType = declaring };
        var parameter = new LocalVariable("value", integer);
        var delegateType = new FunctionType([integer], integer);
        var local = new LocalVariable("read", delegateType);
        var node = HandBuiltModel.Node();
        var result = new InvocationExpression(node, new MethodReferenceExpression(node, member), [new LocalReferenceExpression(node, parameter)], integer, member, [integer]);
        var lambda = new LambdaExpression(node, [parameter], result, null, false, delegateType);
        var call = new InvocationExpression(node, new LocalReferenceExpression(node, local), [HandBuiltModel.Literal(integer, 3)], integer, null, [integer]);
        var method = new Method("Run", integer, [], new MemberModifiers { IsReadonly = passing == "in" })
        {
            DeclaringType = declaring,
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(local, lambda), new ReturnStatement(call, integer)),
        };

        var emitted = Emit(method);

        Assert.Contains($"int read({passing} Counter @this, int value)", emitted);
        Assert.Contains("return @this.Read(value);", emitted);
        Assert.Contains($"return read({passing} this, 3);", emitted);
    }

    [Fact]
    public void ForInitializer_DeclaresTheReceiverFunctionInTheLoopScope()
    {
        var boolean = model.Type("Boolean");
        var advance = new Method("Advance", boolean, [], default) { DeclaringType = owner };
        var function = new FunctionType([], boolean);
        var local = new LocalVariable("next", function);
        var node = HandBuiltModel.Node();
        var result = new InvocationExpression(node, new MethodReferenceExpression(node, advance), [], boolean, advance, []);
        var lambda = new LambdaExpression(node, [], result, null, false, function);
        var condition = new InvocationExpression(node, new LocalReferenceExpression(node, local), [], boolean, null, []);
        var loop = new ForStatement(new LocalDeclarationStatement(local, lambda), condition, null, HandBuiltModel.Block());
        var method = new Method("Run", boolean, [], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(loop, new ReturnStatement(HandBuiltModel.Literal(boolean, false), boolean)),
        };

        var emitted = Emit(method).ReplaceLineEndings("\n");

        Assert.StartsWith("{\n", emitted);
        Assert.Contains("bool next(ref Counter @this)", emitted);
        Assert.Contains("return @this.Advance();", emitted);
        Assert.EndsWith("\n    for (; next(ref this); )\n    {\n    }\n}\nreturn false;\n", emitted);
    }

    [Fact]
    public void ReturnedDelegate_KeepsItsFunctionValueShape()
    {
        var integer = model.Type("Int32");
        var member = new Method("Read", integer, [], default) { DeclaringType = owner };
        var function = new FunctionType([], integer);
        var local = new LocalVariable("read", function);
        var node = HandBuiltModel.Node();
        var result = new InvocationExpression(node, new MethodReferenceExpression(node, member), [], integer, member, []);
        var lambda = new LambdaExpression(node, [], result, null, false, function);
        var call = new InvocationExpression(node, new LocalReferenceExpression(node, local), [], integer, null, []);
        var method = new Method("Observe", function, [], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(local, lambda),
                new ExpressionStatement(call), new ReturnStatement(new LocalReferenceExpression(node, local), function)),
        };

        var emitted = Emit(method);

        Assert.Contains("System.Func<int> read = () => Read();", emitted);
        Assert.Contains("read();", emitted);
        Assert.Contains("return read;", emitted);
    }

    private string Emit(Method method)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitMethodBody(method, method.Body!, writer, diagnostics, owner: owner);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}