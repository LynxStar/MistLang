using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How a body completes the drop of a value whose <c>Drop</c> is async: an async one awaits it where its scope releases the
/// value, or after the last read of a ref local it cannot suspend across, and a synchronous one completes it in place.
/// </summary>
[Trait("Tier", "2")]
public sealed class AsyncDropBodyEmissionTests
{
    private const string Completed = ".Drop().GetAwaiter().GetResult();";

    private readonly LifetimeFragments f = new();
    private readonly ClassType slow = HandBuiltModel.Class("Slow");

    public AsyncDropBodyEmissionTests()
    {
        slow.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        slow.MethodsList.Add(new Method("Drop", f.TaskOf(f.Void), [], default) { DeclaringType = slow });
    }

    [Theory]
    [InlineData(true, "await kept.Drop();")]
    [InlineData(false, "kept" + Completed)]
    public void ALocalsAsyncDropIsCompletedAtScopeExit(bool asynchronous, string expected)
    {
        Assert.Contains(expected, Emitted(asynchronous, Declare(f.Local("kept", slow), Fresh(slow))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "await MistOwnership.EndedAsync(", "static async __e1 => { await __e1.Drop(); }")]
    [InlineData(false, "MistOwnership.Ended(", "static __e1 => { __e1" + Completed + " }")]
    public void ADiscardedValuesAsyncDropIsCompletedAtTheStatement(bool asynchronous, string call, string release)
    {
        var emitted = Emitted(asynchronous, Run(Fresh(slow)));

        Assert.Contains(call, emitted, StringComparison.Ordinal);
        Assert.Contains(release, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "await ")]
    [InlineData(false, "")]
    public void AWithBlocksAsyncDropIsCompletedAsItsScopeEnds(bool asynchronous, string lead)
    {
        var bound = f.Local("bound", slow);
        var emitted = Emitted(asynchronous, With(Fresh(slow), HandBuiltModel.Block(Run(f.Call(f.Risky))), bound));

        Assert.Contains($"{lead}bound{(asynchronous ? ".Drop();" : Completed)}", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ADropMadeWhileARefLocalIsStillReadIsAwaitedAfterItsLastRead()
    {
        var alias = new LocalVariable("alias", f.Boolean) { IsRef = true };
        var emitted = Emitted(true, Declare(alias, f.Condition()), Run(Fresh(slow)), Run(Assign(alias, f.Condition())), Run(f.Call(f.Risky)));

        AssertOrdered(emitted, "MistOwnership.Owe(", "alias = ", AwaitsOwed, "Risky()", "finally", AwaitsOwed);
        Assert.DoesNotContain("GetResult()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ADropMadeAfterARefLocalsLastReadIsAwaitedInPlace()
    {
        var alias = new LocalVariable("alias", f.Boolean) { IsRef = true };
        var emitted = Emitted(true, Declare(alias, f.Condition()), Run(Assign(alias, f.Condition())), Run(Fresh(slow)));

        AssertOrdered(emitted, "alias = ", "await MistOwnership.EndedAsync(");
        Assert.DoesNotContain("Owe(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ALoopThatReadsAnOuterRefLocalAwaitsItsRoundsDropsAfterTheLoop()
    {
        var alias = new LocalVariable("alias", f.Boolean) { IsRef = true };
        var round = f.While(HandBuiltModel.Block(Run(Assign(alias, f.Condition())), Run(Fresh(slow))));
        var emitted = Emitted(true, Declare(alias, f.Condition()), round, Run(f.Call(f.Risky)));

        AssertOrdered(emitted, "while", "MistOwnership.Owe(", AwaitsOwed, "Risky()");
        Assert.DoesNotContain("await MistOwnership", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APatternBindingsDropIsCompletedAsItsStatementEnds(bool asynchronous)
    {
        var emitted = Emitted(asynchronous,
            new IfStatement(f.Is(f.Call(Maybe()), f.Local("held", slow)), HandBuiltModel.Block(Run(f.Call(f.Risky))), null), Run(f.Call(f.Make)));

        AssertOrdered(emitted, "Risky()", "finally", asynchronous ? "await held.Drop();" : "held" + Completed, "Make()");
        Assert.DoesNotContain(asynchronous ? "GetResult()" : "await", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedPatternsDropIsAwaitedBeforeTheElseBranch()
    {
        var test = new BinaryExpression(HandBuiltModel.Node(), f.Is(f.Call(Maybe()), f.Local("held", slow)), BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var emitted = Emitted(true, new IfStatement(test, HandBuiltModel.Block(Run(f.Call(f.Risky))), HandBuiltModel.Block(Run(f.Call(f.Make)))));

        AssertOrdered(emitted, "Risky()", "await held.Drop();", "Make()");
    }

    [Fact]
    public void ARejectedArmsDropIsAwaitedBeforeTheStatementAfterTheSwitch()
    {
        var held = f.Local("held", slow);
        var guarded = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), slow, held), f.Condition(), f.Condition());
        var fallback = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Optional(slow), null), null, f.Condition());
        var choice = new SwitchExpression(HandBuiltModel.Node(), f.Call(Maybe()), [guarded, fallback], f.Boolean);
        var emitted = Emitted(true, Declare(f.Local("chosen", f.Boolean), choice), Run(f.Call(f.Risky)));

        AssertOrdered(emitted, "switch (", "case ", "await __e", ".Drop();", "Risky()");
        Assert.DoesNotContain("Owe(", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AReplacedValuesDropIsAwaitedAfterItsStatementAndBeforeAnOuterValueEnds()
    {
        var (outer, kept) = (f.Local("outer", slow), f.Local("kept", slow));
        var emitted = Emitted(true, Declare(outer, Fresh(slow)), Declare(kept, Fresh(slow)), Run(Assign(kept, Fresh(slow))), Run(f.Call(f.Risky)));

        AssertOrdered(emitted, "MistOwnership.Owe(", AwaitsOwed, "Risky()", AwaitsOwed, "await kept.Drop();", "await outer.Drop();");
    }

    private const string AwaitsOwed = "await System.Threading.Tasks.Task.WhenAll(";

    private Method Maybe()
    {
        return new Method("Maybe", f.Optional(slow), [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private string Emitted(bool asynchronous, params Statement[] statements)
    {
        var method = new Method("Go", asynchronous ? f.TaskOf(f.Void) : f.Void, [], new MemberModifiers { IsStatic = true, IsAsync = asynchronous })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(statements),
        };
        return EmittedMethod(method);
    }

    private static void AssertOrdered(string emitted, params string[] parts)
    {
        var from = 0;
        foreach(var part in parts)
        {
            var at = emitted.IndexOf(part, from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"'{part}' does not follow in:\n{emitted}");
            from = at + part.Length;
        }
    }
}