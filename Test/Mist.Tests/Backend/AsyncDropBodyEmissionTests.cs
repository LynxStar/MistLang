using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// Which releases of a value whose <c>Drop</c> is async suspend the body: those a scope of an async body owes, unless a
/// ref local lives there, which C# cannot keep across an await.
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
    public void ABodyHoldingARefLocalCompletesTheDropInPlace()
    {
        var alias = new LocalVariable("alias", f.Boolean) { IsRef = true };
        var emitted = Emitted(true, Declare(alias, f.Condition()), Run(Fresh(slow)), Run(Assign(alias, f.Condition())));

        Assert.Contains("__e1" + Completed, emitted, StringComparison.Ordinal);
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
}