using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityStoreTests : PurityJudgeFixture
{
    [Fact]
    public void StoreFrozenArgumentIntoOwnedField()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);
        var v2 = new LocalVariable("h", vault);

        var body = HandBuiltModel.Block(
            Declare(v2, New(vault, null)),
            Set(Access(Ref(v2), vaulted), Ref(f)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, StoresUnowned, host, integer, body, [f]);
    }

    [Fact]
    public void StoreFrozenArgumentThroughLocalCallWithReturn()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);
        var v2 = new LocalVariable("h", vault);

        var body = HandBuiltModel.Block(
            Declare(v2, New(vault, null)),
            Statement(Call(stash, Ref(v2), Ref(f))),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, StoresUnowned, host, integer, body, [f]);
    }

    [Fact]
    public void StoreFrozenArgumentThroughLocalCall()
    {
        var f = Input("f", hoard, OwnershipKind.Frozen);
        var v2 = new LocalVariable("h", vault);

        var body = HandBuiltModel.Block(
            Declare(v2, New(vault, null)),
            Statement(Call(stash, Ref(v2), Ref(f))));
        Judge(PurityPromise.Local, StoresUnowned, host, unit, body, [f]);
    }

    [Fact]
    public void StoreSharedStaticIntoFreshField()
    {
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Set(Access(Ref(h), item), StaticRead(pool)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, StoresUnowned, host, integer, body, []);
    }

    [Fact]
    public void StoreSharedStaticIntoReceiverField()
    {
        var body = HandBuiltModel.Block(Set(Bare(shared), StaticRead(pool)));
        Judge(PurityPromise.Local, StoresUnowned, host, unit, body, []);
    }

    [Fact]
    public void StoreUnrestrictedArgumentIntoReceiverField()
    {
        var other = Input("other", bag);

        var body = HandBuiltModel.Block(Set(Bare(shared), Ref(other)));
        Judge(PurityPromise.Local, null, host, unit, body, [other]);
    }

    [Fact]
    public void StoreBorrowedArgumentIntoOwnedReceiverField()
    {
        var lent = Input("other", hoard, OwnershipKind.Borrowed);

        var body = HandBuiltModel.Block(Set(Bare(mine), Ref(lent)));
        Judge(PurityPromise.Local, StoresUnowned, keeper, unit, body, [lent]);
    }

    [Fact]
    public void StoreStringArgumentIntoFreshFieldWithReturn()
    {
        var s = Input("s", text);
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Set(Access(Ref(h), caption), Ref(s)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, null, host, integer, body, [s]);
    }

    [Fact]
    public void StoreStringArgumentIntoFreshField()
    {
        var s = Input("s", text);
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Set(Access(Ref(h), caption), Ref(s)));
        Judge(PurityPromise.Local, null, host, unit, body, [s]);
    }

    [Fact]
    public void StoreStructArgumentIntoFreshFieldWithReturn()
    {
        var p = Input("p", pt);
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Set(Access(Ref(h), point), Ref(p)),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, null, host, integer, body, [p]);
    }

    [Fact]
    public void StoreStructArgumentIntoFreshField()
    {
        var p = Input("p", pt);
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Set(Access(Ref(h), point), Ref(p)));
        Judge(PurityPromise.Local, null, host, unit, body, [p]);
    }

    [Fact]
    public void StoreStringArgumentThroughLocalCall()
    {
        var s = Input("s", text);
        var h = new LocalVariable("h", holder);

        var body = HandBuiltModel.Block(
            Declare(h, New(holder, null)),
            Statement(Call(label, Ref(h), Ref(s))),
            Return(Lit(1)));
        Judge(PurityPromise.Pure, null, host, integer, body, [s]);
    }
}