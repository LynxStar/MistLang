using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Facts.Provisional;

[Trait("Tier", "1")]
public sealed class WaitGraphTests
{
    [Fact]
    public void OneWaitingCopyLeavesOtherArgumentsSynchronous()
    {
        var owner = HandBuiltModel.Class("Owner");
        var method = new Method("Call", owner, [], default) { DeclaringType = owner };
        var wait = new MethodKey(method, owner, [owner]);
        var other = new MethodKey(method, owner, [HandBuiltModel.Class("Other")]);
        var caller = MethodKey.Plain(new Method("Caller", owner, [], default) { DeclaringType = owner });

        var result = WaitGraph.Propagate([
            (caller, false, [new(method, owner, [owner])]),
            (wait, true, []),
            (other, false, [])]);

        Assert.True(result.SetEquals([wait, caller]));
    }

    [Fact]
    public void WaitingPropagatesThroughARecursiveComponentButNotToItsOtherCallees()
    {
        var owner = HandBuiltModel.Class("Owner");
        var a = MethodKey.Plain(new Method("A", owner, [], default) { DeclaringType = owner });
        var b = MethodKey.Plain(new Method("B", owner, [], default) { DeclaringType = owner });
        var waits = MethodKey.Plain(new Method("Wait", owner, [], default) { DeclaringType = owner });
        var leaf = MethodKey.Plain(new Method("Leaf", owner, [], default) { DeclaringType = owner });

        var result = WaitGraph.Propagate([
            (a, false, [b, leaf]),
            (b, false, [a, waits]),
            (waits, true, []),
            (leaf, false, [])]);

        Assert.True(result.SetEquals([a, b, waits]));
    }
}