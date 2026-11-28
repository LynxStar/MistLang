using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A member that holds <c>this</c> owned hands it on through a bare call of a sibling that takes it owned, or through a local
/// function that moves it, so it releases <c>this</c> only on the paths that still hold it.
/// </summary>
[Trait("Tier", "2")]
public sealed class HandedThisLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(ThisTier.Owned, false, "None", 0, 0)]
    [InlineData(ThisTier.Owned, true, "Guarded", 1, 1)]
    [InlineData(ThisTier.Borrowed, false, "AtExit", 0, 1)]
    public void ABareCallOfASiblingThatTakesThisOwnedHandsThisOn(ThisTier sibling, bool branch, string expected, int handed, int drops)
    {
        var spend = new Method("Spend", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = sibling, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(spend);
        Statement called = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), spend), [], f.Void, spend, []));
        var go = Member(branch ? f.If(HandBuiltModel.Block(called)) : called);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), DropInsertion.ReleasedThis(go, go.Body!, LocalLifetimes.Plan(go.Body!, go)));

        var emitted = EmittedMethod(go, f.Token);
        Assert.Equal(handed, emitted.Split("MistOwnership.Handed(this, ref ").Length - 1);
        Assert.Equal(handed, emitted.Split(").Spend()").Length - 1);
        Assert.Equal(drops, emitted.Split("this.Drop();").Length - 1);
    }

    [Theory]
    [InlineData("moves this", true, "Guarded", 1)]
    [InlineData("moves this", false, "Guarded", 1)]
    [InlineData("reads this", true, "AtExit", 0)]
    public void ALocalFunctionThatMovesThisHandsItOnWhereItRuns(string shape, bool branch, string expected, int handed)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Token);
        var inside = Run(f.Call(shape == "moves this" ? f.Take : f.Peek, self));
        var function = new Method("K", f.Void, [], default) { Body = HandBuiltModel.Block(inside), DeclarationNode = HandBuiltModel.Node() };
        Statement called = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], f.Void, function, []));
        var go = Member(new LocalFunctionStatement(function, []), branch ? f.If(HandBuiltModel.Block(called)) : called);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), DropInsertion.ReleasedThis(go, go.Body!, LocalLifetimes.Plan(go.Body!, go)));

        var emitted = EmittedMethod(go, f.Token);
        Assert.Equal(handed, emitted.Split("MistOwnership.Handed(this, ref ").Length - 1);
        Assert.Equal(1, emitted.Split("this.Drop();").Length - 1);
    }

    private Method Member(params Statement[] body)
    {
        var go = new Method("Go", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(go);
        return go;
    }
}