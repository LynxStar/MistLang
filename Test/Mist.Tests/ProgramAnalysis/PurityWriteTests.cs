using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityWriteTests : PurityJudgeFixture
{
    [Fact]
    public void WriteFreshReferenceFieldWithReadback()
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Set(Access(Ref(b), stored), Lit(1)),
            Return(Access(Ref(b), stored)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }

    [Fact]
    public void WriteFreshOwnedFieldWithReadback()
    {
        var ownedHoard = new LocalVariable("b", hoard) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };

        var body = HandBuiltModel.Block(
            Declare(ownedHoard, New(hoard, hoardConstructor)),
            Set(Access(Ref(ownedHoard), hoarded), Lit(1)),
            Return(Access(Ref(ownedHoard), hoarded)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }

    [Fact]
    public void WriteFreshReferenceField()
    {
        var b = new LocalVariable("b", bag);

        var body = HandBuiltModel.Block(
            FreshBag(b),
            Set(Access(Ref(b), stored), Lit(1)));
        Judge(PurityPromise.LocalReadonly, Writes, host, unit, body, []);
    }

    [Fact]
    public void WriteFreshArrayElementWithReadback()
    {
        var xs = new LocalVariable("xs", integers);

        var body = HandBuiltModel.Block(
            Declare(xs, Elements(0, 0)),
            Set(Index(xs), Lit(1)),
            Return(Index(xs)));
        Judge(PurityPromise.Pure, null, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, Writes)]
    public void WriteFreshArrayElement(PurityPromise promise, string? expected)
    {
        var xs = new LocalVariable("xs", integers);

        var body = HandBuiltModel.Block(
            Declare(xs, Elements(0, 0)),
            Set(Index(xs), Lit(1)));
        Judge(promise, expected, host, unit, body, []);
    }

    [Fact]
    public void WriteReceiverFieldWithReturn()
    {
        var body = HandBuiltModel.Block(
            Set(Bare(count), Lit(1)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, Writes, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, Writes)]
    public void WriteReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Set(Bare(count), Lit(1)));
        Judge(promise, expected, host, unit, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, null)]
    [InlineData(PurityPromise.LocalReadonly, Writes)]
    public void WriteOwnedReceiverField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Set(Access(Bare(mine), hoarded), Lit(1)));
        Judge(promise, expected, keeper, unit, body, []);
    }

    [Fact]
    public void WriteSharedReceiverField()
    {
        var body = HandBuiltModel.Block(Set(Access(Bare(shared), stored), Lit(1)));
        Judge(PurityPromise.Local, Writes, host, unit, body, []);
    }

    [Fact]
    public void WriteStaticFieldWithReturn()
    {
        var body = HandBuiltModel.Block(
            Set(StaticRead(counter), Lit(1)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, Writes, host, integer, body, []);
    }

    [Theory]
    [InlineData(PurityPromise.Local, Writes)]
    [InlineData(PurityPromise.LocalReadonly, Writes)]
    public void WriteStaticField(PurityPromise promise, string? expected)
    {
        var body = HandBuiltModel.Block(Set(StaticRead(counter), Lit(1)));
        Judge(promise, expected, host, unit, body, []);
    }

    [Fact]
    public void WriteFrozenArgumentFieldWithReturn()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(
            Set(Access(Ref(f), hoarded), Lit(1)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, Writes, host, integer, body, [f]);
    }

    [Fact]
    public void WriteFrozenArgumentField()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);

        var body = HandBuiltModel.Block(Set(Access(Ref(f), hoarded), Lit(1)));
        Judge(PurityPromise.Local, Writes, host, unit, body, [f]);
    }

    [Fact]
    public void WriteUnrestrictedArgumentFieldWithReturn()
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(
            Set(Access(Ref(x), stored), Lit(1)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, Writes, host, integer, body, [x]);
    }

    [Theory]
    [InlineData(PurityPromise.Local, Writes)]
    [InlineData(PurityPromise.LocalReadonly, Writes)]
    public void WriteUnrestrictedArgumentField(PurityPromise promise, string? expected)
    {
        var x = Input("x", bag);

        var body = HandBuiltModel.Block(Set(Access(Ref(x), stored), Lit(1)));
        Judge(promise, expected, host, unit, body, [x]);
    }
}