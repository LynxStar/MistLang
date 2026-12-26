using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LiftedBodyTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheScheduledBodyReleasesItsLinearReceiverOnceEvenIfTheReadThrows(bool asyncDrop, bool promoted)
    {
        var f = new LifetimeFragments();
        var source = HandBuiltModel.Class("Source");
        source.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        _ = Method(source, "Drop", asyncDrop ? f.TaskOf(f.Void) : f.Void, null, Public with { IsAsync = asyncDrop });
        var open = Method(f.Sink, "Open", source, null, Public with { IsStatic = true });
        var read = Method(source, "Read", f.Int32, null);
        if(promoted)
        {
            f.Model.Model.TaskDrops.RecordDrop(read);
        }

        var result = Call(read, f.Call(open), 10);
        var lift = new AsyncExpression(Node(), result, f.Task, isLift: true);
        var diagnostics = new DiagnosticBag();
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var emitted = BodyEmitter.Render(lift, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(promoted ? "Task.Run(async () =>" : "Task.Run(() =>", emitted);
        AssertOrdered(emitted, "Task.Run(", "try", promoted ? "return await " : "return ", "Open()", ".Read()", "finally",
            asyncDrop && !promoted ? ".Drop().GetAwaiter().GetResult();" : ".Drop();");
        Assert.Equal(1, emitted.Split("Open()", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, emitted.Split(".Drop()", StringSplitOptions.None).Length - 1);
        if(promoted)
        {
            Assert.Contains("await ", emitted[emitted.IndexOf("finally", StringComparison.Ordinal)..]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATrackedResultUsesTheSameReceiverLifetime(bool promoted)
    {
        var f = new LifetimeFragments();
        var coin = f.Coin();
        var read = Method(f.Token, "Read", coin, null);
        if(promoted)
        {
            f.Model.Model.TaskDrops.RecordDrop(read);
        }

        var lift = new AsyncExpression(Node(), Call(read, f.Call(f.Make), 10), f.TaskOf(coin), isLift: true);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(lift, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        AssertOrdered(emitted, promoted ? ".ScheduleAsync(async () =>" : ".Schedule(() =>", "try", "return ", "Make()", "Read(", "finally", ".Drop();");
        Assert.DoesNotContain(".Remember", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructDefaultSchedulesItsOwnAnswerThroughACapturedReceiver(bool promoted)
    {
        var f = new LifetimeFragments();
        var contract = new AbstractType("IWorker", "Probe", null, null, null);
        var worker = Struct("Worker");
        worker.BaseAbstractTypes.Add(contract);
        var slot = Method(contract, "Compute", f.Int32, null);
        var answer = Method(worker, "Compute", f.Int32, Block(Return(Literal(f.Int32, 7))));
        var lift = new AsyncExpression(Node(), Call(slot, null, 10), f.Task, isLift: true);
        var run = Method(contract, "Run", f.Task, Block(Return(lift)));
        if(promoted)
        {
            f.Model.Model.TaskDrops.RecordDrop(answer);
        }

        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var restating = QualifiedCall.Restating(worker, run, []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitRestatedDefault(run, writer, diagnostics, owner: worker);

        Assert.Empty(diagnostics.ToImmutableArray());
        var receiver = IdentifierSpelling.Generated("__mistReceiver", "");
        var head = promoted ? "async () => await " : "() => ";
        AssertOrdered(writer.ToString(), $"var {receiver} = this;", $"Task.Run({head}{receiver}.Compute())");
        Assert.DoesNotContain("this = ", writer.ToString());
    }

    private static void AssertOrdered(string emitted, params string[] parts)
    {
        var start = 0;
        foreach(var part in parts)
        {
            var index = emitted.IndexOf(part, start, StringComparison.Ordinal);
            Assert.True(index >= 0, $"Expected '{part}' after offset {start} in {emitted}");
            start = index + part.Length;
        }
    }
}