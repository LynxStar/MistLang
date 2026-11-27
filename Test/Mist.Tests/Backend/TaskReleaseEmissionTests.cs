using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How a holder completes its task (ownership-v3 Requirement 19.1): an await where the C# body may be async, and a
/// blocking completion where C# forbids an await, which a member that cannot await never promotes away.
/// </summary>
public sealed class TaskReleaseEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("constructor", false)]
    [InlineData("operator", false)]
    [InlineData("drop", false)]
    [InlineData("ref parameter", false)]
    [InlineData("struct instance member", false)]
    [InlineData("struct static member", true)]
    [InlineData("class instance member", true)]
    public void OnlyAMemberCSharpLetsBeAsyncCanAwait(string kind, bool expected)
    {
        var holder = HandBuiltModel.Struct("Gauge");
        var method = kind switch
        {
            "constructor" => new Constructor("Box", f.Box, [], default) { DeclaringType = f.Box },
            "operator" => new Operator(OperatorKind.Plus, f.Int32, [new Parameter("a", f.Box), new Parameter("b", f.Box)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box },
            "drop" => new Method("Drop", f.Void, [], default) { DeclaringType = f.Box },
            "ref parameter" => new Method("Bump", f.Void, [new Parameter("n", f.Int32, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box },
            "struct instance member" => new Method("Tick", f.Void, [], default) { DeclaringType = holder },
            "struct static member" => new Method("Make", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = holder },
            _ => new Method("Run", f.Void, [], default) { DeclaringType = f.Box },
        };

        Assert.Equal(expected, TaskReleases.CanAwait(method));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "await t;")]
    [InlineData(true, "MistTasks.Complete(t);")]
    public void ATaskIsAwaitedWhereTheBodyMayAwaitAndCompletedInPlaceElsewhere(bool blocking, string expected)
    {
        Assert.Equal(expected, TaskReleases.Completion("t", f.Task, blocking));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOptionalTaskIsCompletedOnlyWhenPresent()
    {
        BodyEmitter.ResetTemporaries();

        Assert.Equal("if (p is { } __e1) { MistTasks.Complete(__e1); }", TaskReleases.Completion("p", f.Optional(f.ValueTask), blocking: true));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "await u.AwaitAtScopeExit();")]
    [InlineData(true, "u.Drop();")]
    public void AUnionWithATaskMemberCompletesThroughItsCarrier(bool blocking, string expected)
    {
        Assert.Equal(expected, TaskReleases.Completion("u", new UnionType([f.Text, f.Task]), blocking));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AUnionCarrierAwaitsItsTaskMemberAtScopeExitAndCompletesItInItsDrop()
    {
        var writer = new CSharpWriter();
        UnionDropEmitter.Emit(new UnionType([f.Text, f.Task]), writer);
        var emitted = writer.ToString();

        Assert.Contains("public void Drop()", emitted, StringComparison.Ordinal);
        Assert.Contains("MistTasks.Complete(((System.Threading.Tasks.Task<int>)_value));", emitted, StringComparison.Ordinal);
        Assert.Contains("public async System.Threading.Tasks.ValueTask AwaitAtScopeExit()", emitted, StringComparison.Ordinal);
        Assert.Contains("await ((System.Threading.Tasks.Task<int>)_value);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AHolderDropsATaskFieldByCompletingItInPlace()
    {
        var holder = HandBuiltModel.Class("Keeper");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var job = new Field("Job", f.Task, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(job);
        BodyEmitter.ResetTemporaries();

        Assert.Equal([job], DropInsertion.DroppableFields(holder));
        Assert.True(DropInsertion.SynthesizesDrop(holder));
        Assert.Equal("if (this.Job is { } __e1) { MistTasks.Complete(__e1); }", DropInsertion.FieldDrop(job));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConstructorHoldingATaskCompletesItInPlace()
    {
        var t = f.Local("t", f.Task);
        var body = HandBuiltModel.Block(Declare(t, f.Call(f.Producing(f.Task))));
        var constructor = new Constructor("Box", f.Box, [], default) { DeclaringType = f.Box, Body = body, DeclarationNode = HandBuiltModel.Node() };

        var emitted = EmittedMethod(constructor);

        Assert.Contains("MistTasks.Complete(t);", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("await", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASplitTaskTargetIsAwaitedOnceAtScopeExit()
    {
        var t = f.Local("t", f.Task);
        var n = f.Local("n", f.Int32);
        var split = new TupleDeconstructionStatement([t, n], f.Tuple(f.Call(f.Producing(f.Task)), HandBuiltModel.Literal(f.Int32, 1)));

        var emitted = Emitted(HandBuiltModel.Block(split, Run(f.Call(f.Risky))));

        _ = Assert.Single(emitted.Split("await t;", StringSplitOptions.None).Skip(1));
        Assert.Contains("finally", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAsyncBlockIsAnAsyncLambdaExactlyWhenItOwesAnAwait(bool holdsATask)
    {
        var t = f.Local("t", f.Task);
        Statement[] statements = holdsATask ? [Declare(t, f.Call(f.Producing(f.Task)))] : [Run(f.Call(f.Risky))];
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(statements), f.Task, isValueTask: false);
        var held = f.Local("done", f.Task);

        var emitted = Emitted(HandBuiltModel.Block(Declare(held, block)));

        Assert.Equal(holdsATask, emitted.Contains("Task.Run(async () =>", StringComparison.Ordinal));
        Assert.Equal(holdsATask, emitted.Contains("await t;", StringComparison.Ordinal));
    }
}