using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityReadTests : PurityJudgeFixture
{
    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadReadonlyReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Bare(seed)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadReadonlyStaticField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(StaticRead(limit)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadReadonlyFieldOfArgument(PurityPromise promise, string? expected)
    {
        var v = Input("v", vec);

        var body = HandBuiltModel.Block(Return(Access(Ref(v), axis)));
        Judge(promise, expected, host, integer, body, [v]);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadStructValueField(PurityPromise promise, string? expected)
    {
        var p = Input("p", pt);

        var body = HandBuiltModel.Block(Return(Access(Ref(p), coordinate)));
        Judge(promise, expected, host, integer, body, [p]);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadFreshReferenceField(PurityPromise promise, string? expected)
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Return(Access(Ref(b), stored)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadFreshArrayElement(PurityPromise promise, string? expected)
    {
        var xs = new LocalVariable("xs", integers);

        var body = HandBuiltModel.Block(
            Declare(xs, Elements(1)),
            Return(Index(xs)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, ReadsArgument)]
    [InlineData(PurityPromise.LocalReadonly, ReadsArgument)]
    public void ReadFrozenArgumentField(PurityPromise promise, string? expected)
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(Return(Access(Ref(f), hoarded)));
        Judge(promise, expected, host, integer, body, [f]);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, ReadsMutable)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadMutableReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Bare(count)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, ReadsMutable)]
    [InlineData(PurityPromise.Local, ReadsMutable)]
    [InlineData(PurityPromise.LocalReadonly, ReadsMutable)]
    public void ReadMutableStaticField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(StaticRead(counter)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, ReadsMutable)]
    [InlineData(PurityPromise.Local, ReadsArgument)]
    [InlineData(PurityPromise.LocalReadonly, ReadsArgument)]
    public void ReadUnrestrictedArgumentField(PurityPromise promise, string? expected)
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(Return(Access(Ref(x), stored)));
        Judge(promise, expected, host, integer, body, [x]);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, ReadsMutable)]
    [InlineData(PurityPromise.Local, ReadsMutable)]
    [InlineData(PurityPromise.LocalReadonly, ReadsMutable)]
    public void ReadSharedField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Access(Bare(shared), stored)));
        Judge(promise, expected, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, ReadsMutable)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadOwnedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Return(Access(Bare(mine), hoarded)));
        Judge(promise, expected, keeper, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Pure, null)]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, null)]
    public void ReadReadonlyFieldOfFreshValue(PurityPromise promise, string? expected)
    {
        var freshVec = new LocalVariable("v", vec);

        var body = HandBuiltModel.Block(
            Declare(freshVec, New(vec, vecConstructor, Lit(1))),
            Return(Access(Ref(freshVec), axis)));
        Judge(promise, expected, host, integer, body, []);
    }
}