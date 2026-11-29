using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A move through a <c>ref</c> local of an owned local is a move out of that local (ownership-v3 Requirement 9.4): its
/// scope-exit release is gone on that path, the new owner releases the value once, and a moving pattern or an owned local
/// that takes the value through the alias owns it outright.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefAliasMoveTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("passed to an owned parameter", false)]
    [InlineData("returned", false)]
    [InlineData("lent to a frozen parameter", true)]
    public void AMoveThroughARefLocalConsumesTheLocalItAliases(string use, bool released)
    {
        var t = f.Local("t", ownership: OwnershipKind.Owned);
        var r = new LocalVariable("r", f.Token) { IsRef = true };
        var declared = Declare(t, f.New(1));
        Statement through = use switch
        {
            "passed to an owned parameter" => Run(f.Call(f.Take, Ref(r))),
            "returned" => Return(Ref(r)),
            _ => Run(f.Call(f.Peek, Ref(r))),
        };

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(declared, Declare(r, Ref(t)), through));

        Assert.Equal(released ? LifetimeRelease.AtExit : LifetimeRelease.None, plan.ReleaseOf(declared));
    }

    [Theory]
    [InlineData("passed to an owned parameter", false)]
    [InlineData("returned", false)]
    [InlineData("lent to a frozen parameter", true)]
    public void AMoveThroughARefLocalOfAnOwnedParameterConsumesIt(string use, bool released)
    {
        var t = Tiered("t", f.Token);
        var r = new LocalVariable("r", f.Token) { IsRef = true };
        Statement through = use switch
        {
            "passed to an owned parameter" => Run(f.Call(f.Take, Ref(r))),
            "returned" => Return(Ref(r)),
            _ => Run(f.Call(f.Peek, Ref(r))),
        };
        var method = f.Function("M", HandBuiltModel.Block(Declare(r, Ref(t)), through), t);

        var release = DropInsertion.ReleasedParameters(method, method.Body!, LocalLifetimes.Plan(method.Body!, method));

        Assert.Equal(released ? LifetimeRelease.AtExit : LifetimeRelease.None, release.SingleOrDefault().Release);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMovingPatternThroughARefLocalOwnsWhatItTakes(bool readAfter)
    {
        var t = f.Local("t", ownership: OwnershipKind.Owned);
        var r = new LocalVariable("r", f.Token) { IsRef = true };
        var x = f.Local("x", ownership: OwnershipKind.Owned);
        Statement[] statements = [Declare(t, f.New(1)), Declare(r, Ref(t)), When(f.Moving(Ref(r), x), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(x)))))];

        var found = f.AnalyzeMoves(HandBuiltModel.Block([.. statements, .. readAfter ? [Run(f.Call(f.Peek, Ref(t)))] : Array.Empty<Statement>()]));

        Assert.Equal(readAfter ? ["MIST0227"] : [], found.Select(Number));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOwnedLocalTakingAValueThroughARefLocalOwnsIt(bool readAfter)
    {
        var t = f.Local("t", ownership: OwnershipKind.Owned);
        var r = new LocalVariable("r", f.Token) { IsRef = true };
        var a = f.Local("a", ownership: OwnershipKind.Owned);
        Statement[] statements = [Declare(t, f.New(1)), Declare(r, Ref(t)), Declare(a, Ref(r)), Run(f.Call(f.Take, Ref(a)))];

        var found = f.AnalyzeMoves(HandBuiltModel.Block([.. statements, .. readAfter ? [Run(f.Call(f.Peek, Ref(t)))] : Array.Empty<Statement>()]));

        Assert.Equal(readAfter ? ["MIST0227"] : [], found.Select(Number));
    }

    private static string Number(Diagnostic diagnostic)
    {
        return diagnostic.Number.Value;
    }
}