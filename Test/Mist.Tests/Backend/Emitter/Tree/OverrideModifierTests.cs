using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Tree;

[Trait("Tier", "1")]
public sealed class OverrideModifierTests
{
    [Fact]
    public void OnlyASealedFillClosesTheSlot()
    {
        var method = new Method("Fill", HandBuiltModel.Class("Item"), [], new MemberModifiers { IsSealed = true });

        Assert.True(TreeBuilder.SealedOverride(method, true));
        Assert.False(TreeBuilder.SealedOverride(method, false));
    }

    [Fact]
    public void ASynchronousSlotCompletesTheMappedAsyncMemberOnce()
    {
        var reader = new CsNamed("Probe", "Reader");
        var result = new CsNamed("System", "Int32");
        var slot = new CsSignature(reader, "Read", result, false, []);
        var answer = new CsSignature(new CsNamed("Probe", "Meter"), "Next", result, false, [], Async: true);

        var bridge = TreeBuilder.Forward(new Forwarder(slot, answer, Getter: false));

        Assert.Same(reader, bridge.Implements);
        var value = Assert.IsType<CsReturn>(Assert.Single(bridge.Body.Statements)).Value;
        var awaiter = receiverOf(value, "GetResult");
        var call = receiverOf(awaiter, "GetAwaiter");
        _ = Assert.IsType<CsThis>(receiverOf(call, "Next"));

        static CsExpression receiverOf(CsExpression? expression, string name)
        {
            var invocation = Assert.IsType<CsCall>(expression);
            Assert.Empty(invocation.Arguments);
            var member = Assert.IsType<CsMember>(invocation.Target);
            Assert.Equal(name, member.Name);
            return member.Receiver;
        }
    }
}