using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LoopTestCarrierEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AWhileTestThatBindsReleasesItsTemporaryAfterTheBody()
    {
        var t = new LocalVariable("t", f.Token) { InfersOwnership = true };

        Assert.Equal(
            """
            Token __e1 = default!;
            var __e2 = false;
            try
            {
                while (MistOwnership.Taken(__e1 = new Token(1), ref __e2) is Token t)
                {
                    try
                    {
                        var __e3 = false;
                        MistOwnership.Handing(ref __e3, ref __e2);
                        try
                        {
                            t.Use();
                        }
                        finally
                        {
                            if (__e3)
                            {
                                __e3 = false; t.Drop();
                            }
                        }
                    }
                    finally
                    {
                        if (__e2)
                        {
                            __e2 = false;
                            __e1.Drop();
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
            Emitted(HandBuiltModel.Block(new WhileStatement(f.Is(f.New(1), t), HandBuiltModel.Block(Run(f.CallOn(Ref(t), conditional: false)))))));
    }

    [Fact]
    public void AForTestThatBindsReleasesItsTemporaryAfterTheStep()
    {
        var t = new LocalVariable("t", f.Token) { InfersOwnership = true };

        Assert.Equal(
            """
            Token __e1 = default!;
            var __e2 = false;
            try
            {
                {
                    while (true)
                    {
                        if (!(MistOwnership.Taken(__e1 = new Token(1), ref __e2) is Token t))
                        {
                            break;
                        }

                        try
                        {
                            var __e3 = false;
                            MistOwnership.Handing(ref __e3, ref __e2);
                            try
                            {
                                {
                                    t.Use();
                                }
                                t.Use();
                            }
                            finally
                            {
                                if (__e3)
                                {
                                    __e3 = false; t.Drop();
                                }
                            }
                        }
                        finally
                        {
                            if (__e2)
                            {
                                __e2 = false;
                                __e1.Drop();
                            }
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
            Emitted(HandBuiltModel.Block(new ForStatement(null, f.Is(f.New(1), t), f.CallOn(Ref(t), conditional: false), HandBuiltModel.Block(Run(f.CallOn(Ref(t), conditional: false)))))));
    }

    [Fact]
    public void AWhileTestThatBindsNothingReleasesItsTemporaryAsTheBodyBegins()
    {
        Assert.Equal(
            """
            Token __e1 = default!;
            var __e2 = false;
            try
            {
                while (MistOwnership.Taken(__e1 = new Token(1), ref __e2) is Token)
                {
                    if (__e2)
                    {
                        __e2 = false;
                        __e1.Drop();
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
            Emitted(HandBuiltModel.Block(new WhileStatement(new IsPatternExpression(
                HandBuiltModel.Node(), f.New(1), new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), f.Boolean),
                HandBuiltModel.Block()))));
    }
}