using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class TaskReleaseEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, "await t;")]
    [InlineData(true, "MistTasks.Complete(t);")]
    public void ATaskIsAwaitedWhereTheBodyMayAwaitAndCompletedInPlaceElsewhere(bool blocking, string expected)
    {
        Assert.Equal(expected, TaskReleases.Completion("t", f.Task, blocking));
    }

    [Theory]
    [InlineData(false, true, "if ((await t) is { } __e1) { __e1.Drop(); }")]
    [InlineData(true, true, "if (t.GetAwaiter().GetResult() is { } __e1) { __e1.Drop(); }")]
    [InlineData(false, false, "await t;")]
    public void ADiscardedTaskDropsTheRelevantResultNobodyTakes(bool blocking, bool dropsResult, string expected)
    {
        BodyEmitter.ResetTemporaries();

        Assert.Equal(expected, TaskReleases.Completion("t", f.TaskOf(f.Shared), blocking, dropsResult));
    }

    [Fact]
    public void ADiscardedTaskOfATaskAwaitsTheInnerTask()
    {
        BodyEmitter.ResetTemporaries();

        Assert.Equal("if ((await t) is { } __e1) { await __e1; }", TaskReleases.Completion("t", f.TaskOf(f.Task), blocking: false, dropsResult: true));
    }

    [Fact]
    public void AnOptionalTaskIsCompletedOnlyWhenPresent()
    {
        BodyEmitter.ResetTemporaries();

        Assert.Equal("if (p is { } __e1) { MistTasks.Complete(__e1); }", TaskReleases.Completion("p", f.Optional(f.ValueTask), blocking: true));
    }

    [Theory]
    [InlineData(false, "await u.AwaitAtScopeExit();")]
    [InlineData(true, "u.Drop();")]
    public void AUnionWithATaskMemberCompletesThroughItsCarrier(bool blocking, string expected)
    {
        Assert.Equal(expected, TaskReleases.Completion("u", new UnionType([f.Text, f.Task]), blocking));
    }

    [Fact]
    public void AReplacedTaskIsKeptAsTheTaskItsHolderCarries()
    {
        Assert.Equal("t", TaskReleases.Pending("t", f.Task));
        Assert.Equal("t", TaskReleases.Pending("t", f.Optional(f.Task)));
        Assert.Equal("t.AsTask()", TaskReleases.Pending("t", f.ValueTask));
        Assert.Equal("t?.AsTask()", TaskReleases.Pending("t", f.Optional(f.ValueTask)));
        Assert.Equal("t.AwaitAtScopeExit().AsTask()", TaskReleases.Pending("t", new UnionType([f.Text, f.Task])));
    }

    [Fact]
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
    public void AUnionCarrierSpellsTheAbsenceOfAValueTaskMemberAsANullableValue()
    {
        var union = new UnionType([f.Text, f.ValueTask]);
        var writer = new CSharpWriter();

        using(TypeNameEmitter.Oblivious())
        {
            UnionCarrierEmitter.Emit("Carrier", union, new Dictionary<string, UnionType>(), writer);
        }

        Assert.Contains($"public System.Threading.Tasks.ValueTask<int>? {UnionCarrierNames.NarrowingAccessor(f.ValueTask, union)} =>", writer.ToString(), StringComparison.Ordinal);
    }
}