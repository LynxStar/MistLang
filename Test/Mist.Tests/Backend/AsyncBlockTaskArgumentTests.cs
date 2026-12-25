using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncBlockTaskArgumentTests
{
    private readonly HandBuiltModel built = new();

    private IMistType Produced(string held)
    {
        var integer = built.Type("Int32");
        return held switch
        {
            "int" => integer,
            "task" => Task(integer),
            "optional void task" => built.Interner.GetOrCreateUnionType([Task(built.Type("Void")), built.Type("Void")]),
            "optional task" => built.Interner.GetOrCreateUnionType([Task(integer), built.Type("Void")]),
            _ => new ConstructedType(built.Type("ValueTask<>"), [integer]),
        };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("int", "")]
    [InlineData("value task", "")]
    [InlineData("task", "<System.Threading.Tasks.Task<int>>")]
    [InlineData("optional void task", "<System.Threading.Tasks.Task?>")]
    [InlineData("optional task", "<System.Threading.Tasks.Task<int>?>")]
    public void OnlyATaskHeldByTheTaskIsNamedToTaskRun(string held, string argument)
    {
        Assert.Equal(argument, TaskProjection.RunArgument(Task(Produced(held))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABlockThatProducesATaskKeepsTheTaskItProduces()
    {
        var inner = Produced("task");
        var body = HandBuiltModel.Block(LifetimeFragments.Return(LifetimeFragments.Ref(new LocalVariable("held", inner))));
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(new AsyncBlockExpression(HandBuiltModel.Node(), body, Task(inner), isValueTask: false), writer, new DiagnosticBag());

        Assert.StartsWith("System.Threading.Tasks.Task.Run<System.Threading.Tasks.Task<int>>(() =>", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ALiftThatProducesAnOptionalTaskKeepsTheTaskItProduces()
    {
        var held = Produced("optional task");
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(
            new AsyncExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(new LocalVariable("held", held)), Task(held), isLift: true), writer, new DiagnosticBag());

        Assert.Equal("System.Threading.Tasks.Task.Run<System.Threading.Tasks.Task<int>?>(() => held)", writer.ToString());
    }

    private ConstructedType Task(IMistType held)
    {
        return new ConstructedType(built.Type("Task<>"), [held]);
    }
}