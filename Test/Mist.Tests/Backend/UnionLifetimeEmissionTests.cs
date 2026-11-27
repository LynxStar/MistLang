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
    public void AMovingPatternsBranchReleasesThePayloadThroughTheUnionAndClearsItsFlag()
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
                    try
                    {
                    }
                    finally
                    {
                        if (__e1)
                        {
                            __e1 = false;
                            u.Drop();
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
    public void ATemporaryScrutineesPatternVariableReleasesItAtTheBranchEnd()
    {
        var t = f.Local("t");
        var make = f.Making("Open", f.TokenOrText);

        Assert.Equal(
            """
            if (Sink.Open().AsTokenOrNull is Token t)
            {
                try
                {
                }
                finally
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(When(f.Moving(f.Call(make), t), HandBuiltModel.Block()))));
    }

    /// <summary>
    /// The old value is read before the new one is made, but released only once it is stored, so a
    /// release that throws leaves the holder owning the new value alone.
    /// </summary>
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
                var __e2 = u;
                Union_String_Token __e3 = MistOwnership.Handed(o, ref __e1);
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
                var __e2 = u;
                Union_String_Token __e3 = new Token(2);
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