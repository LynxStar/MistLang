using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
    public void ABindingRefusedAsAMoveWhileInstalledIsMovedForItsNextUse(bool dotNet)
    {
        var e = ContextBound("e", f.Engine);
        var handed = new CloneExpression(HandBuiltModel.Node(37), Ref(e, 37)) { PendingFrom = e };
        var keep = dotNet
            ? new Method("WriteLine", f.Void, [new Parameter("value", f.Model.Type("Object"))], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = HandBuiltModel.Class("Console") }
            : Static("Keep", f.Void, Tiered("e", OwnershipKind.Owned, f.Engine));
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(Run(Pass(keep, handed)), Run(CallOn(Ref(e), f.Rev))), e));

        Assert.Equal(["MIST0479", "MIST0227"], Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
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

    [Theory]
    [InlineData("calls a borrowed member", ThisTier.Borrowed)]
    [InlineData("passes it borrowed", ThisTier.Borrowed)]
    [InlineData("writes its field", ThisTier.Borrowed)]
    [InlineData("passes it frozen", ThisTier.Frozen)]
    [InlineData("copies it and changes the copy", ThisTier.Borrowed)]
    public void ABindingOverAFieldOfThisRaisesItsMemberToTheBindingsUse(string use, ThisTier tier)
    {
        var line = Hold(f.Engine, "Line", conn);
        var n = Hold(conn, "N", f.Int32);
        var bump = f.Method(conn, "Bump", ThisTier.Borrowed);
        conn.MethodsList.Add(new Method("Clone", conn, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = conn });
        var c = ContextBound("c", conn);
        var y = Local("y", conn, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(c)) { PendingInto = y, PendingFrom = c };
        Statement[] uses = use switch
        {
            "calls a borrowed member" => [Run(CallOn(Ref(c), bump))],
            "passes it borrowed" => [Run(Pass(Static("Lend", f.Void, Tiered("c", OwnershipKind.Borrowed, conn)), Ref(c)))],
            "writes its field" => [Run(Assign(Access(Ref(c), n), HandBuiltModel.Literal(f.Int32, 5L)))],
            "passes it frozen" => [Run(Pass(Static("Freeze", f.Void, Tiered("c", OwnershipKind.Frozen, conn)), Ref(c)))],
            _ => [Declare(y, copy), Run(CallOn(Ref(y), bump))],
        };
        var member = f.Body(f.Engine, "Use", null, new WithBlockStatement(Access(This(f.Engine), line), HandBuiltModel.Block(uses), c));
        using var entered = Entered();

        var tiers = new ThisTiers();
        Assert.Equal(tier, tiers.Inferred(member));
        Assert.Equal(tier == ThisTier.Borrowed, tiers.FieldUses(member)[line].HasFlag(FieldUse.Writes));
        Assert.Equal(tier, LocalOwnership.For(member.Body!).Of(c));
        Assert.Equal(use == "copies it and changes the copy", LocalOwnership.IsElided(copy));
        Assert.Empty(Diagnose(member.Body!, member));
    }

    [Theory]
    [InlineData("this", "stores the field", "MIST0479")]
    [InlineData("this", "calls a member that replaces it", "MIST0479")]
    [InlineData("this", "uses the field by its path", "MIST0229")]
    [InlineData("a borrowed holder", "stores the field", "MIST0479")]
    [InlineData("a borrowed holder", "calls a member that replaces it", "MIST0479")]
    [InlineData("this", "is installed while a frozen lease of the field is live", "MIST0229")]
    public void WhileABindingOverAFieldIsInstalledNothingReplacesTheField(string holding, string change, string refusal)
    {
        var line = Hold(f.Engine, "Line", conn);
        var bump = f.Method(conn, "Bump", ThisTier.Borrowed);
        var reset = f.Body(f.Engine, "Reset", null, Run(Assign(Access(This(f.Engine), line), New(conn))));
        var holder = Bound(Tiered("engine", OwnershipKind.Borrowed, f.Engine));
        Expression at()
        {
            return holding == "this" ? This(f.Engine) : Ref(holder);
        }

        var c = ContextBound("c", conn);
        var k = Local("k", conn, OwnershipKind.Frozen);
        var frozen = change == "is installed while a frozen lease of the field is live";
        Expression changed = change switch
        {
            "stores the field" => Assign(Access(at(), line, 37), New(conn)),
            "calls a member that replaces it" => CallOn(at(), reset, 37),
            _ when frozen => CallOn(Ref(k), use),
            _ => CallOn(Access(at(), line, 37), use),
        };
        var scope = new WithBlockStatement(Access(at(), line, frozen ? 37 : 0), HandBuiltModel.Block(Run(CallOn(Ref(c), bump)), Run(changed)), c);
        var member = frozen ? f.Body(f.Engine, "M", ThisTier.Borrowed, Declare(k, Access(at(), line)), scope) : f.Body(f.Engine, "M", ThisTier.Borrowed, scope);
        using var entered = Entered();

        var found = Diagnose(member.Body!, member);
        Assert.Equal(refusal, Assert.Single(found).Number.Value);
        Assert.Equal(change == "calls a member that replaces it" ? 0 : 37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body, object? member = null)
    {
        return
        [
            .. f.Model.Analyze(new OwnershipAnalyzer(), body, member: member), .. f.Model.Analyze(new TierAnalyzer(), body, member: member),
            .. f.Model.Analyze(new TierInferenceAnalyzer(), body, member: member),
        ];
    }

    private IDisposable Entered()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([f.Engine, conn]);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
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