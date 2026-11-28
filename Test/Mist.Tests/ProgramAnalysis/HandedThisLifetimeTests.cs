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
    [InlineData(ThisTier.Owned, false, "None")]
    [InlineData(ThisTier.Owned, true, "Guarded")]
    [InlineData(ThisTier.Borrowed, false, "AtExit")]
    public void ABareCallOfASiblingThatTakesThisOwnedHandsThisOn(ThisTier sibling, bool branch, string expected)
    {
        var spend = new Method("Spend", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = sibling, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(spend);
        Statement called = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), spend), [], f.Void, spend, []));
        var go = Member(branch ? f.If(HandBuiltModel.Block(called)) : called);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), DropInsertion.ReleasedThis(go, go.Body!, LocalLifetimes.Plan(go.Body!, go)));
    }

    [Theory]
    [InlineData("moves this", true, "Guarded")]
    [InlineData("moves this", false, "Guarded")]
    [InlineData("reads this", true, "AtExit")]
    public void ALocalFunctionThatMovesThisHandsItOnWhereItRuns(string shape, bool branch, string expected)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Token);
        var inside = Run(f.Call(shape == "moves this" ? f.Take : f.Peek, self));
        var function = new Method("K", f.Void, [], default) { Body = HandBuiltModel.Block(inside), DeclarationNode = HandBuiltModel.Node() };
        Statement called = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], f.Void, function, []));
        var go = Member(new LocalFunctionStatement(function, []), branch ? f.If(HandBuiltModel.Block(called)) : called);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), DropInsertion.ReleasedThis(go, go.Body!, LocalLifetimes.Plan(go.Body!, go)));
    }

    private Method Member(params Statement[] body)
    {
        var go = new Method("Go", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(go);
        return go;
    }
}