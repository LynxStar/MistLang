using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityMethodCallTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void CallPureMethodOnArgument(PurityPromise promise, string? expected)
    {
        var v = Input("v", vec);

        var body = HandBuiltModel.Block(Return(Call(doubled, Ref(v))));
        Judge(promise, expected, host, integer, body, [v]);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void CallPureMethodOnFreshReceiver(PurityPromise promise, string? expected)
    {
        var freshVec = new LocalVariable("v", vec);

        var body = HandBuiltModel.Block(
            Declare(freshVec, New(vec, vecConstructor, Lit(1))),
            Return(Call(doubled, Ref(freshVec))));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void CallLocalReadonlyMethodOnFreshReceiver(PurityPromise promise, string? expected)
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Return(Call(bagSize, Ref(b))));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null, null)]
    [InlineData(PurityPromise.Local, CallsImpure, null)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure, null)]
    [InlineData(PurityPromise.Local, CallsImpure, "an owned receiver")]
    public void CallLocalReadonlyMethodOnFrozenArgument(PurityPromise promise, string? expected, string? receiverNeeded)
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(Return(Call(hoardSize, Ref(f))));
        Judge(promise, expected, host, integer, body, [f], receiverNeeded);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure, null)]
    [InlineData(PurityPromise.Pure, CallsImpure, "a receiver the scope creates itself")]
    public void CallLocalReadonlyMethodOnUnrestrictedArgument(PurityPromise promise, string? expected, string? receiverNeeded)
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(Return(Call(bagSize, Ref(x))));
        Judge(promise, expected, host, integer, body, [x], receiverNeeded);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void CallLocalReadonlyMethodOnOwnedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Call(hoardSize, Bare(mine))));
        Judge(promise, expected, keeper, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallLocalReadonlyMethodOnSharedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Call(bagSize, Bare(shared))));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void CallLocalReadonlyMethodOnThis(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Call(hostSize, null)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Fact]
    public void CallLocalMethodOnFreshReceiverWithReadback()
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Statement(Call(bagAdd, Ref(b), Lit(1))),
            Return(Access(Ref(b), stored)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallLocalMethodOnFreshReceiver(PurityPromise promise, string? expected)
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Statement(Call(bagAdd, Ref(b), Lit(1))));
        Judge(promise, expected, host, unit, body, []);
    }

    [Fact]
    public void CallLocalMethodWithReadonlyStaticArgument()
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Statement(Call(bagAdd, Ref(b), StaticRead(limit))),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure, null)]
    [InlineData(PurityPromise.Pure, CallsImpure, "an owned receiver")]
    public void CallLocalMethodOnFrozenArgument(PurityPromise promise, string? expected, string? receiverNeeded)
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(
            Statement(Call(hoardAdd, Ref(f), Lit(1))),
            Return(Lit(1)));
        Judge(promise, expected, host, integer, body, [f], receiverNeeded);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure, null)]
    [InlineData(PurityPromise.Local, CallsImpure, "a receiver the scope creates itself")]
    public void CallLocalMethodOnUnrestrictedArgument(PurityPromise promise, string? expected, string? receiverNeeded)
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(
            Statement(Call(bagAdd, Ref(x), Lit(1))),
            Return(Lit(1)));
        Judge(promise, expected, host, integer, body, [x], receiverNeeded);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallLocalMethodOnThis(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Statement(Call(hostAdd, null, Lit(1))));
        Judge(promise, expected, host, unit, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallLocalMethodOnOwnedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Statement(Call(hoardAdd, Bare(mine), Lit(1))));
        Judge(promise, expected, keeper, unit, body, []);
    }

    [Fact]
    public void CallLocalMethodOnSharedReceiverField()
    {
        var body = HandBuiltModel.Block(Statement(Call(bagAdd, Bare(shared), Lit(1))));
        Judge(PurityPromise.Local, CallsImpure, host, unit, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, CallsImpure)]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallReadonlyMethodOnFreshReceiver(PurityPromise promise, string? expected)
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Return(Call(bagPeek, Ref(b))));
        Judge(promise, expected, host, integer, body, []);
    }

    [Fact]
    public void CallReadonlyMethodOnFrozenArgument()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(Return(Call(hoardPeek, Ref(f))));
        Judge(PurityPromise.Pure, CallsImpure, host, integer, body, [f]);
    }

    [Fact]
    public void CallReadonlyMethodOnUnrestrictedArgument()
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(Return(Call(bagPeek, Ref(x))));
        Judge(PurityPromise.Pure, CallsImpure, host, integer, body, [x]);
    }

    [Theory]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallReadonlyMethodOnThis(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Call(hostPeek, null)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallReadonlyMethodOnSharedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Call(bagPeek, Bare(shared))));
        Judge(promise, expected, host, integer, body, []);
    }

    [Fact]
    public void CallUnmarkedMethodOnFreshReceiverWithReturn()
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Statement(Call(bagPoke, Ref(b))),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, CallsImpure, host, integer, body, []);
    }

    [Fact]
    public void CallUnmarkedMethodOnFreshReceiver()
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Statement(Call(bagPoke, Ref(b))));
        Judge(PurityPromise.Local, CallsImpure, host, unit, body, []);
    }

    [Fact]
    public void CallUnmarkedMethodOnFrozenArgument()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(
            Statement(Call(hoardPoke, Ref(f))),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, CallsImpure, host, integer, body, [f]);
    }

    [Fact]
    public void CallUnmarkedMethodOnUnrestrictedArgument()
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(
            Statement(Call(bagPoke, Ref(x))),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, CallsImpure, host, integer, body, [x]);
    }

    [Theory]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallUnmarkedMethodOnThis(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Statement(Call(hostPoke, null)));
        Judge(promise, expected, host, unit, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, CallsImpure)]
    [InlineData(PurityPromise.LocalReadonly, CallsImpure)]
    public void CallUnmarkedMethodOnSharedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Statement(Call(bagPoke, Bare(shared))));
        Judge(promise, expected, host, unit, body, []);
    }
}