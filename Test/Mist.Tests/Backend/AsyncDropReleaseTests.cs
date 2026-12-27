using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The task an inserted <c>Drop</c> returns is completed by the release that called it (func-async-auto-await-fix 2.3
/// and 2.4, structured-concurrency 7.1 and 7.2), whichever holder ends the value.
/// </summary>
[Trait("Tier", "1")]
public sealed class AsyncDropReleaseTests
{
    private readonly LifetimeFragments f = new();
    private readonly ClassType slow;

    public AsyncDropReleaseTests()
    {
        slow = Dropping("Slow", f.TaskOf(f.Void));
        BodyEmitter.ResetTemporaries();
    }

    [Theory]
    [InlineData(true, "await s.Drop();")]
    [InlineData(false, "s.Drop().GetAwaiter().GetResult();")]
    public void AnAsyncDropsTaskIsAwaitedWhereTheBodyMaySuspendAndCompletedInPlaceElsewhere(bool awaits, string expected)
    {
        Assert.Equal(expected, DropInsertion.EndChain("s", slow, blocking: false, awaitsDrop: awaits));
        Assert.Equal(expected, DropInsertion.Release("s", slow, awaits));
    }

    [Theory]
    [InlineData(true, "if (s is { } __e1) { await __e1.Drop(); }")]
    [InlineData(false, "s?.Drop().GetAwaiter().GetResult();")]
    public void AnAbsentValueHasNoTaskToComplete(bool awaits, string expected)
    {
        Assert.Equal(expected, DropInsertion.EndChain("s", f.Optional(slow), blocking: false, awaitsDrop: awaits));
    }

    [Theory]
    [InlineData(true, "(await s.Drop()).Drop();")]
    [InlineData(false, "(s.Drop().GetAwaiter().GetResult()).Drop();")]
    public void TheDroppableResultOfADropsTaskIsDroppedInTurn(bool awaits, string expected)
    {
        Assert.Equal(expected, DropInsertion.EndChain("s", Dropping("Boxed", f.TaskOf(f.Shared)), blocking: false, awaitsDrop: awaits));
    }

    [Theory]
    [InlineData(true, "await await s.Drop();")]
    [InlineData(false, "s.Drop().GetAwaiter().GetResult().GetAwaiter().GetResult();")]
    public void ATaskOfATaskIsCompletedToItsEnd(bool awaits, string expected)
    {
        Assert.Equal(expected, DropInsertion.EndChain("s", Dropping("Nested", f.TaskOf(f.Task)), blocking: false, awaitsDrop: awaits));
    }

    [Fact]
    public void AValueTaskCompletesInPlaceThroughItsTask()
    {
        Assert.Equal("s.Drop().AsTask().GetAwaiter().GetResult()", DropInsertion.DropChain("s", Dropping("Brief", f.ValueTask)));
    }

    [Fact]
    public void ATypeInheritingAnAsyncDropCompletesIt()
    {
        var derived = HandBuiltModel.Class("Derived");
        derived.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        derived.BaseType = slow;

        Assert.Equal("s.Drop().GetAwaiter().GetResult()", DropInsertion.DropChain("s", derived));
    }

    [Fact]
    public void AFieldsAsyncDropIsCompletedByItsHolder()
    {
        var held = new Field("Held", slow, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };

        Assert.Equal("this.Held.Drop().GetAwaiter().GetResult();", DropInsertion.FieldDrop(held));
        Assert.Equal("await this.Held.Drop();", DropInsertion.FieldDrop(held, null, awaits: true));
    }

    [Fact]
    public void AHolderWhoseDropCompletesAFieldsTaskIsAwaitedAwayFromTheBody()
    {
        var holder = HandBuiltModel.Class("Keeper");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        holder.FieldsList.Add(new Field("Held", slow, OwnershipKind.Unrestricted, default) { DeclaringType = holder });

        Assert.Equal("h.Drop();", DropInsertion.EndChain("h", holder, blocking: false));
        Assert.Equal("await MistOwnership.EndedAsync(h, __e1 => System.Threading.Tasks.Task.Run(() => { __e1.Drop(); }));",
            DropInsertion.EndChain("h", holder, blocking: false, awaitsDrop: true));
    }

    [Fact]
    public void AUnionCarrierAwaitsTheDropOfTheMemberItHolds()
    {
        var union = new UnionType([f.Text, slow]);
        var writer = new CSharpWriter();
        UnionDropEmitter.Emit(union, writer);
        var emitted = writer.ToString();

        Assert.Contains("((Slow)_value).Drop().GetAwaiter().GetResult();", emitted, StringComparison.Ordinal);
        Assert.Contains("await ((Slow)_value).Drop();", emitted, StringComparison.Ordinal);
        Assert.Equal("await u.AwaitAtScopeExit();", DropInsertion.EndChain("u", union, blocking: false, awaitsDrop: true));
        Assert.Equal("u.Drop();", DropInsertion.EndChain("u", union, blocking: false));
    }

    [Fact]
    public void ASynchronousDropIsCalledAlikeInEveryBody()
    {
        Assert.False(DropInsertion.AwaitsDrop(f.Shared));
        Assert.Equal("s.Drop();", DropInsertion.EndChain("s", f.Shared, blocking: false, awaitsDrop: true));
        Assert.Equal("s.Drop();", DropInsertion.Release("s", f.Shared, awaits: true));
    }

    [Fact]
    public void TheDropOfADropsTaskResultIsAnEffectOfTheRelease()
    {
        var boxed = Dropping("Boxed", f.TaskOf(f.Shared));

        Assert.Equal([boxed.MethodsList[0], f.Shared.MethodsList[0]], PurityJudge.Drops(CloneDerivation.Empty, boxed, awaitable: false).Select(drop => drop.Drop));
    }

    private static ClassType Dropping(string name, IMistType returned)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.MethodsList.Add(new Method("Drop", returned, [], default) { DeclaringType = type });
        return type;
    }
}