using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class VoidLambdaAtGenericResultEmissionTests
{
    private readonly HandBuiltModel model = new();

    private readonly ClassType owner = HandBuiltModel.Class("Program");

    private IMistType Void => model.Type("Void");

    [Fact]
    public void AVoidCallBodyAtAResultInferredVoid_YieldsTheUnitValue()
    {
        var emitted = Emit(Call(Generic(), Lambda()));

        Assert.Contains("Hello();", emitted, StringComparison.Ordinal);
        Assert.Contains("return Standard.Void.Instance;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("=> Hello()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ABlockBodyAtAResultInferredVoid_ReturnsTheUnitValueOnEveryPath()
    {
        var early = new IfStatement(HandBuiltModel.Literal(model.Type("Boolean"), true), HandBuiltModel.Block(new ReturnStatement(null, Void)), null);
        var block = HandBuiltModel.Block(early, new ExpressionStatement(Hello()));

        var emitted = Emit(Call(Generic(), new LambdaExpression(HandBuiltModel.Node(), [], null, block, false, new FunctionType([], Void))));

        Assert.Equal(2, emitted.Split("return Standard.Void.Instance;").Length - 1);
        Assert.DoesNotContain("return;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ANestedVoidLambda_KeepsItsBareReturn()
    {
        var inner = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(new ReturnStatement(null, Void)), false, new FunctionType([], Void));
        var local = new LocalVariable("inner", inner.Type);
        var block = HandBuiltModel.Block(new LocalDeclarationStatement(local, inner));

        var emitted = Emit(Call(Generic(), new LambdaExpression(HandBuiltModel.Node(), [], null, block, false, new FunctionType([], Void))));

        Assert.Contains("return;", emitted, StringComparison.Ordinal);
        Assert.Equal(1, emitted.Split("return Standard.Void.Instance;").Length - 1);
    }

    [Fact]
    public void AVoidCallBodyAtAVoidResult_StaysAnExpressionBody()
    {
        var run = new Method("Run", Void, [new Parameter("f", new FunctionType([], Void))], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };

        Assert.Equal("Run(() => Hello())", Emit(Call(run, Lambda())));
    }

    [Fact]
    public void AValueBodyAtAResultInferredVoid_IsDiscardedBeforeTheUnitIsReturned()
    {
        var emitted = Emit(Call(Generic(), new LambdaExpression(HandBuiltModel.Node(), [], HandBuiltModel.Literal(model.Type("Int32"), 5L), null, false, new FunctionType([], Void))));

        Assert.Matches(@"_ = 5;\s+return Standard\.Void\.Instance;", emitted);
        Assert.DoesNotContain("return 5", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AFunctionVariableAtAResultInferredVoid_IsWrappedInOneThatReturnsTheUnit()
    {
        BodyEmitter.ResetTemporaries();

        Assert.Equal(
            "Call<Void>(((System.Func<System.Action, System.Func<Void>>)(__e1 => () => { __e1(); return Standard.Void.Instance; }))(g))",
            Emit(Call(Generic(), Variable(new FunctionType([], Void)))));
    }

    [Fact]
    public void AnOptionalFunctionVariable_StaysAbsentThroughItsWrapping()
    {
        BodyEmitter.ResetTemporaries();
        var optional = Optional(new FunctionType([], Void));

        Assert.Contains("__e1 is null ? null : () => { __e1(); return Standard.Void.Instance; }",
            Emit(Call(Generic(isOptional: true), Variable(optional), optional)), StringComparison.Ordinal);
    }

    [Fact]
    public void ABlockLambdaAtAnOptionalResultInferredVoid_ReturnsTheUnit()
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(new ExpressionStatement(Hello())), false, new FunctionType([], Void));

        Assert.Contains("return Standard.Void.Instance;", Emit(Call(Generic(isOptional: true), lambda, Optional(lambda.Type))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("variable", "(g)")]
    [InlineData("lambda", "(() => t)")]
    [InlineData("group", "(Zero)")]
    public void AFunctionOfABareTaskAtATaskOfAResultInferredVoid_IsAwaitedBeforeTheUnitIsReturned(string form, string supplied)
    {
        BodyEmitter.ResetTemporaries();
        var task = model.Interner.GetOrCreateConstructedType(model.Type("Task<>"), [Void]);
        var function = new FunctionType([], task);
        var zero = new Method("Zero", task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        Expression value = form switch
        {
            "variable" => Variable(function),
            "lambda" => new LambdaExpression(HandBuiltModel.Node(), [], new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", task)), null, false, function),
            _ => new FunctionReferenceExpression(HandBuiltModel.Node(), null, zero, function),
        };

        var emitted = Emit(Call(Generic(isTask: true), value, function));

        Assert.Contains("(__e1 => async () => { await __e1(); return Standard.Void.Instance; }))" + supplied, emitted, StringComparison.Ordinal);
    }

    private static LocalReferenceExpression Variable(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("g", type));
    }

    private IMistType Optional(IMistType type)
    {
        return model.Interner.GetOrCreateUnionType([type, Void]);
    }

    private Method Generic(bool isOptional = false, bool isTask = false)
    {
        var result = new TypeParameter("R", 0, new Scope(owner.Scope), declaringType: null);
        var slot = new FunctionType([], isTask ? model.Interner.GetOrCreateConstructedType(model.Type("Task<>"), [result]) : result);
        var call = new Method("Call", result, [new Parameter("f", isOptional ? Optional(slot) : slot)], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        call.TypeParametersList.Add(result);
        return call;
    }

    private LambdaExpression Lambda()
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], Hello(), null, false, new FunctionType([], Void));
    }

    private InvocationExpression Hello()
    {
        var hello = new Method("Hello", Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), hello), [], Void, hello, []);
    }

    private InvocationExpression Call(Method callee, Expression argument, IMistType? closed = null)
    {
        var typeArguments = callee.TypeParametersList.Count == 0 ? null : new[] { Void };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee, typeArguments), [argument],
            Void, callee, [closed ?? new FunctionType([], Void)]);
    }

    private static string Emit(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag()).ReplaceLineEndings("\n");
    }
}