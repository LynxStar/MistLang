using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 13.4 over hand-built bodies: a with binding of an owned value is an owned local of its context,
/// so it takes what it installs, may not hand it on while installed, and a field some other holder keeps is only viewed.
/// </summary>
[Trait("Tier", "2")]
public sealed class WithBindingTierTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType conn = Class("Conn", new MemberModifiers { IsOwned = true });
    private readonly Method use;

    public WithBindingTierTests()
    {
        _ = f.Body(conn, "Drop", null);
        use = f.Method(conn, "Use", ThisTier.ReadonlyRef);
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
    }

    [Fact]
    public void ABindingTakesAnOwnedLocalAndReleasesItAtItsEnd()
    {
        var c = Local("c", conn, infers: true);
        var d = ContextBound("d", conn);
        var body = HandBuiltModel.Block(Declare(c, New(conn)), new WithBlockStatement(Ref(c), HandBuiltModel.Block(Run(CallOn(Ref(d), use))), d));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(d));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ALocalABindingTookIsRefusedOnceWhenUsedAfterTheScope()
    {
        var c = Local("c", conn, infers: true);
        var d = ContextBound("d", conn);
        var body = HandBuiltModel.Block(Declare(c, New(conn)), new WithBlockStatement(Ref(c), HandBuiltModel.Block(), d), Run(CallOn(Ref(c, 37), use, 37)));

        var found = Diagnose(body);
        Assert.Equal("MIST0227", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ABindingHandedToAnOwnerWhileInstalledIsRefusedAndNotCloned()
    {
        var e = ContextBound("e", f.Engine);
        var handed = new CloneExpression(HandBuiltModel.Node(37), Ref(e, 37)) { PendingFrom = e };
        var keep = Static("Keep", f.Void, Tiered("e", OwnershipKind.Owned, f.Engine));
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(Run(Pass(keep, handed))), e));

        Assert.False(LocalOwnership.For(body).Applies(handed));
        Assert.Equal(["MIST0479"], Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABindingRefusedAsAMoveWhileInstalledStaysLiveForItsNextUse(bool dotNet)
    {
        var e = ContextBound("e", f.Engine);
        var handed = new CloneExpression(HandBuiltModel.Node(37), Ref(e, 37)) { PendingFrom = e };
        var keep = dotNet
            ? new Method("WriteLine", f.Void, [new Parameter("value", f.Model.Type("Object"))], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = HandBuiltModel.Class("Console") }
            : Static("Keep", f.Void, Tiered("e", OwnershipKind.Owned, f.Engine));
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(Run(Pass(keep, handed)), Run(CallOn(Ref(e), f.Rev))), e));

        Assert.Equal(["MIST0479"], Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ABindingOfALinearLocalReadAgainIsReportedOnceAsAMove()
    {
        var t = Local("t", f.Ticket, infers: true);
        var u = ContextBound("u", f.Ticket);
        var see = Static("See", f.Void, Tiered("t", OwnershipKind.Frozen, f.Ticket));
        var body = HandBuiltModel.Block(Declare(t, New(f.Ticket)), new WithBlockStatement(Ref(t), HandBuiltModel.Block(), u), Run(Pass(see, Ref(t, 37))));

        var found = Diagnose(body);
        Assert.Equal("MIST0227", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData("a borrowed holder", true)]
    [InlineData("a borrowed holder", false)]
    [InlineData("this", true)]
    [InlineData("this", false)]
    public void AFieldAnotherHolderKeepsIsOnlyViewedByTheScopeThatInstallsIt(string holding, bool named)
    {
        var line = Hold(f.Engine, "Line", conn);
        var holder = Bound(Tiered("engine", OwnershipKind.Borrowed, f.Engine));
        var c = ContextBound("c", conn);
        var value = Access(holding == "this" ? This(f.Engine) : Ref(holder), line);
        var read = Access(holding == "this" ? This(f.Engine) : Ref(holder), line);
        var body = HandBuiltModel.Block(new WithBlockStatement(value, HandBuiltModel.Block(), named ? c : null), Run(CallOn(read, use)));

        Assert.True(LocalOwnership.For(body).IsView(value));
        Assert.Empty(Diagnose(body));
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }

    private static LocalVariable ContextBound(string name, IMistType type)
    {
        return new LocalVariable(name, type) { IsContextBound = true };
    }

    private static Parameter Tiered(string name, OwnershipKind ownership, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}