using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// How a body completes the drop of a value whose <c>Drop</c> is async: an async one awaits it where its scope releases the
/// value, or as the body ends where it cannot suspend there, and a synchronous one completes it in place.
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
    public void ABodyHoldingARefLocalAwaitsTheDropAsItEnds()
    {
        var alias = new LocalVariable("alias", f.Boolean) { IsRef = true };
        var emitted = Emitted(true, Declare(alias, f.Condition()), Run(Fresh(slow)), Run(Assign(alias, f.Condition())));

        Assert.Contains("static async __e3 => { await __e3.Drop(); });", emitted, StringComparison.Ordinal);
        AssertOwed(emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APatternBindingsDropIsAwaitedAsAnAsyncBodyEndsAndCompletedInPlaceElsewhere(bool asynchronous)
    {
        var make = new Method("Maybe", f.Optional(slow), [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var test = f.Is(f.Call(make), f.Local("held", slow));
        var emitted = Emitted(asynchronous, new IfStatement(test, HandBuiltModel.Block(Run(f.Call(f.Risky))), null));

        if(asynchronous)
        {
            AssertOwed(emitted);
            return;
        }

        Assert.Contains(Completed, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("await", emitted, StringComparison.Ordinal);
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

    private static void AssertOwed(string emitted)
    {
        Assert.Matches(@"MistOwnership\.Owe\((__e\d+), [\s\S]*finally\s*\{\s*await System\.Threading\.Tasks\.Task\.WhenAll\(\1\);", emitted);
        Assert.DoesNotContain("GetResult()", emitted, StringComparison.Ordinal);
    }
}