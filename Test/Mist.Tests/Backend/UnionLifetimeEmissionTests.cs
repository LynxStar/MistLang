using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionLifetimeEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AUnionLocalIsReleasedThroughItsCarrierAndAnOptionalOnlyWhenPresent()
    {
        var u = f.Local("u", f.TokenOrText);
        var m = f.Local("m", f.Optional(f.Token));

        Assert.Equal(
            """
            Union_String_Token u = new Token(1);
            try
            {
                Token? m = new Token(2);
                try
                {
                }
                finally
                {
                    m?.Drop();
                }
            }
            finally
            {
                u.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(u, f.New(1)), Declare(m, f.New(2)))));
    }

    [Fact]
    public void AMovingPatternsBranchClearsTheHoldersFlagAndReleasesItsVariable()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");

        Assert.Equal(
            """
            Union_String_Token u = new Token(1);
            var __e1 = true;
            try
            {
                if (u.AsTokenOrNull is Token t)
                {
                    var __e2 = false;
                    MistOwnership.Handing(ref __e2, ref __e1);
                    try
                    {
                    }
                    finally
                    {
                        if (__e2)
                        {
                            __e2 = false; t.Drop();
                        }
                    }
                }
            }
            finally
            {
                if (__e1)
                {
                    u.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), HandBuiltModel.Block()))));
    }

    [Fact]
    public void ATemporaryScrutineeIsHeldUntilItsStatementEnds()
    {
        var t = f.Local("t");
        var make = f.Making("Open", f.TokenOrText);

        Assert.Equal(
            """
            Union_String_Token __e1 = default!;
            var __e2 = false;
            try
            {
                if (MistOwnership.Taken(__e1 = Sink.Open(), ref __e2).AsTokenOrNull is Token t)
                {
                    var __e3 = false;
                    MistOwnership.Handing(ref __e3, ref __e2);
                    try
                    {
                    }
                    finally
                    {
                        if (__e3)
                        {
                            __e3 = false; t.Drop();
                        }
                    }
                }
            }
            finally
            {
                if (__e2)
                {
                    __e2 = false; __e1.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(When(f.Moving(f.Call(make), t), HandBuiltModel.Block()))));
    }

    [Fact]
    public void AWithReleasesEveryMemberThatHasADrop()
    {
        var a = f.Local("a", new UnionType([f.Text, f.Once]));

        Assert.Equal(
            """
            {
                Union_Once_String a = Sink.OpenOnce();
                var __e1 = true;
                MistContext.Push<Union_Once_String>(a);
                try
                {
                }
                finally
                {
                    MistContext.Pop<Union_Once_String>();
                    if (__e1)
                    {
                        __e1 = false;
                        a.Drop();
                    }
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(With(f.Call(f.Making("OpenOnce", a.Type)), HandBuiltModel.Block(), a))));
    }

    [Fact]
    public void ASelectionClearsTheFlagOfTheHolderItsTakenArmReads()
    {
        var a = f.Local("a");
        var b = f.Local("b");
        var x = f.Local("x");

        Assert.Equal(
            """
            Token a = new Token(1);
            var __e1 = true;
            try
            {
                Token b = new Token(2);
                var __e2 = true;
                try
                {
                    Token x = flag switch { var _ when flag => MistOwnership.Handed(a, ref __e1), var _ => MistOwnership.Handed(b, ref __e2) };
                    try
                    {
                    }
                    finally
                    {
                        x.Drop();
                    }
                }
                finally
                {
                    if (__e2)
                    {
                        b.Drop();
                    }
                }
            }
            finally
            {
                if (__e1)
                {
                    a.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(a, f.New(1)), Declare(b, f.New(2)), Declare(x, f.Selected("switch", Ref(a), Ref(b))))));
    }

    [Fact]
    public void AnAssignmentInsideAnExpressionEndsTheOldValueOnceTheNewOneIsStored()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                Sink.Peek(MistOwnership.Taken(MistOwnership.Replaced(ref t, new Token(2), ref __e1, static __e2 => { __e2.Drop(); }), ref __e1));
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(f.Peek, Assign(t, f.New(2)))))));
    }

    [Fact]
    public void AnAssignmentEndsTheValueOfARelevantUnionItReplaces()
    {
        var r = f.Local("r", new UnionType([f.Text, f.Shared]));

        Assert.Equal(
            """
            Union_Shared_String r = new Shared(1);
            try
            {
                Union_Shared_String __e2 = new Shared(2);
                var __e1 = r;
                r = __e2;
                __e1.Drop();
            }
            finally
            {
                r.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(r, f.New(1, f.Shared)), Run(Assign(r, f.New(2, f.Shared))))));
    }

    [Fact]
    public void AnOwnedUnionParameterIsReleasedThroughItsCarrier()
    {
        var u = Owned("u", f.TokenOrText);

        Assert.Equal(
            """
            try
            {
            }
            finally
            {
                u.Drop();
            }
            """.ReplaceLineEndings("\n"),
            EmittedMethod(f.Function("Keep", HandBuiltModel.Block(), u)));
    }

    [Fact]
    public void AnAssignmentEndsTheOldValueAfterStoringTheNewOne()
    {
        var u = f.Local("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);
        var o = f.Local("o", f.TokenOrText);

        Assert.Equal(
            """
            Union_String_Token o = new Token(2);
            var __e1 = true;
            try
            {
                Union_String_Token u = new Token(1);
                Union_String_Token __e3 = MistOwnership.Handed(o, ref __e1);
                var __e2 = u;
                u = __e3;
                __e2.Drop();
                Sink.TakeUnion(u);
            }
            finally
            {
                if (__e1)
                {
                    o.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(o, f.New(2)), Declare(u, f.New(1)), Run(Assign(u, Ref(o))), Run(f.Call(take, Ref(u))))));
    }

    [Fact]
    public void AnAssignmentOverAMaybeMovedValueReadsTheFlagOnceTheNewValueIsMade()
    {
        var u = f.Local("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);

        Assert.Equal(
            """
            Union_String_Token u = new Token(1);
            var __e1 = true;
            try
            {
                if (flag)
                {
                    Sink.TakeUnion(MistOwnership.Handed(u, ref __e1));
                }
                Union_String_Token __e3 = new Token(2);
                var __e2 = u;
                var __e4 = __e1;
                u = __e3;
                __e1 = true;
                if (__e4)
                {
                    __e2.Drop();
                }
            }
            finally
            {
                if (__e1)
                {
                    u.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(u, f.New(1)), f.If(HandBuiltModel.Block(Run(f.Call(take, Ref(u))))), Run(Assign(u, f.New(2))))));
    }
}