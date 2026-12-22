using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DiscardedLambdaResultEmissionTests
{
    private readonly HandBuiltModel model = new();

    private IMistType Int => model.Type("Int32");

    private IMistType Void => model.Type("Void");

    [Fact]
    public void AValueBodyAtAVoidResult_IsDiscardedInsideABlock()
    {
        var x = new LocalVariable("x", Int);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Read(x), BinaryOperatorKind.Add, HandBuiltModel.Literal(Int, 1L), Int);

        var emitted = Emit(new LambdaExpression(HandBuiltModel.Node(), [x], sum, null, false, new FunctionType([Int], Void)));

        Assert.Contains("_ = x + 1;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("=> x + 1", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueBodyWhoseOperandsRunAhead_IsStillDiscarded()
    {
        var owner = HandBuiltModel.Class("Log");
        var f = new Method("F", Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var show = new Method("Show", Int, [new Parameter("unit", Void)], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var shown = Call(show, Call(f));
        var sum = new BinaryExpression(HandBuiltModel.Node(), shown, BinaryOperatorKind.Add, HandBuiltModel.Literal(Int, 1L), Int);
        var x = new LocalVariable("x", Int);

        var emitted = Emit(new LambdaExpression(HandBuiltModel.Node(), [x], sum, null, false, new FunctionType([Int], Void)));

        Assert.Contains("F();", emitted, StringComparison.Ordinal);
        Assert.Contains("_ = Show(Standard.Void.Instance) + 1;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAssignmentOrCallBody_StaysAnExpressionBody()
    {
        var counter = new LocalVariable("counter", Int);
        var x = new LocalVariable("x", Int);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), Read(counter), Read(x), Int);
        var owner = HandBuiltModel.Class("Log");
        var f = new Method("F", Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };

        Assert.Equal("(int x) => counter = x", Emit(new LambdaExpression(HandBuiltModel.Node(), [x], assignment, null, false, new FunctionType([Int], Void))));
        Assert.Equal("(int x) => F()", Emit(new LambdaExpression(HandBuiltModel.Node(), [x], Call(f), null, false, new FunctionType([Int], Void))));
    }

    [Theory]
    [InlineData("task", "await __e1;")]
    [InlineData("value-task-of-token", "if ((await __e1) is { } __e2) { __e2.Drop(); }")]
    public void AnAsyncLambdaAwaitsTheTaskItDiscards_AsItsBlockFormDoes(string pending, string release)
    {
        var f = new LifetimeFragments();
        var returned = pending == "task" ? f.Task : f.ValueTaskOf(f.Token);
        var later = new Method("Later", returned, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var target = f.Model.Interner.GetOrCreateFunctionType([], f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Void]));

        var expressed = Stored(f, new LambdaExpression(HandBuiltModel.Node(), [], f.Call(later), null, false, target) { IsAsync = true });
        var block = Stored(f, new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(LifetimeFragments.Run(f.Call(later))), false, target) { IsAsync = true });

        Assert.Equal(block, expressed);
        Assert.Contains($"    var __e1 = Sink.Later();\n    try\n    {{\n    }}\n    finally\n    {{\n        {release}\n    }}", expressed, StringComparison.Ordinal);
        Assert.DoesNotContain("GetResult", expressed, StringComparison.Ordinal);
        Assert.DoesNotContain("MistTasks.Complete", expressed, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAsyncLambdaAwaitsASelectionOfTasksItDiscards()
    {
        var f = new LifetimeFragments();
        var later = new Method("Later", f.Task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var target = f.Model.Interner.GetOrCreateFunctionType([], f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Void]));
        var chosen = new CoalesceExpression(HandBuiltModel.Node(), f.Call(later), f.Call(later), f.Task);

        var emitted = Stored(f, new LambdaExpression(HandBuiltModel.Node(), [], chosen, null, false, target) { IsAsync = true });

        Assert.Contains("    var __e1 = Sink.Later() ?? Sink.Later();\n    try\n    {\n    }\n    finally\n    {\n        await __e1;\n    }", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("GetResult", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistTasks.Complete", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAsyncLambdaDropsARelevantValueItDiscards()
    {
        var f = new LifetimeFragments();
        var target = f.Model.Interner.GetOrCreateFunctionType([], f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Void]));

        var emitted = Stored(f, new LambdaExpression(HandBuiltModel.Node(), [], f.Call(f.Make), null, false, target) { IsAsync = true });

        Assert.Contains("= async () => MistOwnership.Ended(Sink.Make(), static __e1 => { __e1.Drop(); });", emitted, StringComparison.Ordinal);
    }

    private static string Stored(LifetimeFragments f, LambdaExpression lambda)
    {
        return LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Declare(f.Local("run", lambda.Type), lambda)));
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments,
            method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static string Emit(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag()).ReplaceLineEndings("\n");
    }
}