// the shape of the task-combinator runtime, and of a call whose result is discarded.
// The wrappers exist to supply the declared shape, so where nothing observes it -- a statement-position
// await -- the CLR call is written directly and no wrapper is owed.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TaskCombinatorEmissionTests
{
    [Fact]
    public void OnlyTheVoidWhenAllIsAsync()
    {
        var writer = new CSharpWriter();

        TaskCombinators.Emit(writer);
        var text = writer.ToString();

        Assert.Contains("public static async global::System.Threading.Tasks.Task<global::Standard.Void[]> WhenAll(", text);
        Assert.Contains("public static global::System.Threading.Tasks.Task<T[]> WhenAll<T>(", text);
        Assert.Contains("public static global::System.Threading.Tasks.Task WhenAny(", text);
        Assert.Contains("public static global::System.Threading.Tasks.Task<T> WhenAny<T>(", text);
        Assert.Equal(1, text.Split("async ").Length - 1);
    }

    [Fact]
    public void ADiscardedCombinatorCallsTheClrDirectly()
    {
        var text = Emit(new ExpressionStatement(AwaitedWhenAll()));

        Assert.Equal("await global::System.Threading.Tasks.Task.WhenAll(pending);", text.Trim());
        Assert.False(TaskCombinators.Used());
    }

    [Fact]
    public void AnObservedCombinatorGoesThroughTheWrapper()
    {
        var call = AwaitedWhenAll();
        var text = Emit(new LocalDeclarationStatement(new LocalVariable("settled", call.Type), call));

        Assert.Contains("settled = await global::MistTasks.WhenAll(pending);", text, StringComparison.Ordinal);
        Assert.True(TaskCombinators.Used());
    }

    private static InvocationExpression AwaitedWhenAll()
    {
        var node = HandBuiltModel.Node();
        var task = new ClassType("Task<>", "Standard", null, null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };
        var unit = SizedSequenceTypes.VoidType;
        var unitTask = new ConstructedType(task, [unit]);
        var tasks = SizedSequenceTypes.ArrayOf(unitTask, length: null);
        var result = SizedSequenceTypes.ArrayOf(unit, length: null);
        var resultTask = new ConstructedType(task, [result]);
        var whenAll = new Method("WhenAll", resultTask, [new Parameter("tasks", tasks)],
            new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = task,
        };
        var target = new MemberAccessExpression(node, new TypeReferenceExpression(node, unitTask), whenAll.Name, resultTask);
        var pending = new LocalReferenceExpression(node, new LocalVariable("pending", tasks));
        var call = new InvocationExpression(node, target, [pending], resultTask, whenAll, [tasks]);
        var drop = new Method("Drop", result, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
        return new InvocationExpression(node, new MemberAccessExpression(node, call, drop.Name, result), [], result, drop, [])
        {
            IsImplicit = true,
        };
    }

    private static string Emit(Statement statement)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TaskCombinators.Reset();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}