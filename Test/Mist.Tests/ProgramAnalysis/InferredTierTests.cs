using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 13 over hand-built bodies: an untiered local of an owned value type takes owned, borrowed,
/// frozen or readonly ref, in that order, from what its value grants and its uses need, never a shared reference; a
/// pending clone is made only where the local it fills is owned and its source is a lease; and a local no tier fits is
/// refused once.
/// </summary>
[Trait("Tier", "2")]
public sealed class InferredTierTests
{
    private readonly OwnedSlotFragments f = new();

    public InferredTierTests()
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
    }

    [Fact]
    public void AConstructionWithNoDemandIsOwnedAndLendsItsOwnedField()
    {
        var rig = Local("rig", f.Rig, infers: true);
        var body = HandBuiltModel.Block(Declare(rig, New(f.Rig)), Run(CallOn(Access(Ref(rig), f.First), f.Rev)));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(rig));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ACopyOfABorrowedParameterLendsAndIsNotCloned()
    {
        var p = Lease("p", OwnershipKind.Borrowed);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(p));
        var body = HandBuiltModel.Block(Declare(x, clone), Run(CallOn(Ref(x), f.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Borrowed, locals.Of(x));
        Assert.False(locals.Applies(clone));
        Assert.Empty(Diagnose(body));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "returned")]
    [InlineData(OwnershipKind.Frozen, "changed")]
    [InlineData(OwnershipKind.Borrowed, "swapped")]
    public void ALeaseCopyNoLeaseTierServesIsOwnedByItsClone(OwnershipKind lent, string use)
    {
        var p = Lease("p", lent);
        var spare = Local("spare", f.Engine, OwnershipKind.Owned);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(p));
        Statement used = use switch
        {
            "returned" => new ReturnStatement(Ref(x), f.Engine),
            "changed" => Run(CallOn(Ref(x), f.Rev)),
            _ => Run(new SwapExpression(HandBuiltModel.Node(), Ref(x), Ref(spare), f.Void)),
        };
        var body = HandBuiltModel.Block(Declare(spare, New(f.Engine)), Declare(x, clone), used);

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Owned, locals.Of(x));
        Assert.True(locals.Applies(clone));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ACopyOfAnOwnedLocalNotUsedAgainIsAMoveAndNotAClone()
    {
        var y = Local("y", f.Engine, infers: true);
        var x = Local("x", f.Engine, infers: true);
        var clone = Into(x, Ref(y), from: y);
        var body = HandBuiltModel.Block(Declare(y, New(f.Engine)), Declare(x, clone), new ReturnStatement(Ref(x), f.Engine));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Owned, locals.Of(y));
        Assert.Equal(ThisTier.Owned, locals.Of(x));
        Assert.False(locals.Applies(clone));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void AFreshLocalHandedToAnOwnerMovesAndIsRefusedOnceAfterwards()
    {
        var x = Local("x", f.Engine, infers: true);
        var handed = new CloneExpression(HandBuiltModel.Node(), Ref(x)) { PendingFrom = x };
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Run(Pass(Keep(), handed)), Run(CallOn(Ref(x), f.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.False(locals.Applies(handed));
        Assert.Equal(["MIST0227"], Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ALeaseLocalReadAfterItIsHandedToAnOwnerStaysALeaseAndTheHandOffIsCloned()
    {
        var p = Lease("p", OwnershipKind.Borrowed);
        var y = Local("y", f.Engine, infers: true);
        var handed = new CloneExpression(HandBuiltModel.Node(), Ref(y)) { PendingFrom = y };
        var body = HandBuiltModel.Block(Declare(y, Into(y, Ref(p))), Run(Pass(Keep(), handed)), Run(CallOn(Ref(y), f.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Borrowed, locals.Of(y));
        Assert.True(locals.Applies(handed));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ASlotBorrowOfACopyWhoseSourceIsUsedLaterFitsNoTier()
    {
        var o = Bound(Declared("o", OwnershipKind.Owned));
        var x = Local("x", f.Engine, infers: true);
        var rotate = Static("Rotate", f.Void, Declared("s", OwnershipKind.Borrowed, isRef: true));
        var body = HandBuiltModel.Block(Declare(x, Ref(o)), Run(Pass(rotate, Ref(x, 37))), Run(CallOn(Ref(o), f.Rev)));

        var found = Diagnose(body);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData("a borrowed holder", true)]
    [InlineData("an owned local", false)]
    [InlineData("an alias of this", true)]
    [InlineData("this", true)]
    public void AFieldLeaseIsGrantedOnlyThroughAHolderTheBodyTracks(string holder, bool refused)
    {
        var dog = holder switch
        {
            "a borrowed holder" => Bound(Declared("dog", OwnershipKind.Borrowed, type: f.Dog)),
            "an owned local" => Local("dog", f.Dog, OwnershipKind.Owned),
            _ => Local("dog", f.Dog, infers: true),
        };
        var collar = Local("collar", f.Engine, infers: true);
        var read = Access(holder == "this" ? This(f.Dog) : Ref(dog), f.Collar, 37);
        Statement[] opening = holder switch
        {
            "an owned local" => [Declare(dog, New(f.Dog))],
            "an alias of this" => [Declare(dog, This(f.Dog))],
            _ => [],
        };
        var body = HandBuiltModel.Block([.. opening, Declare(collar, Into(collar, read)), Run(CallOn(Ref(collar), f.Rev))]);

        var refusals = f.Model.Analyze(new TierInferenceAnalyzer(), body);
        Assert.Equal(refused ? ["MIST0569"] : [], refusals.Select(diagnostic => diagnostic.Number.Value));
        if(refused)
        {
            Assert.Contains("':='", refusals[0].Message, StringComparison.Ordinal);
            Assert.Equal(37, Assert.IsType<SourceRange>(refusals[0].Location).Offset);
        }
        else
        {
            Assert.Empty(Diagnose(body));
        }
    }

    [Fact]
    public void ADeconstructionTargetOfAFreshElementOwnsIt()
    {
        var n = Local("n", f.Int32, infers: true);
        var t = Local("t", f.Ticket, infers: true);
        var burn = Static("Burn", f.Void, Declared("t", OwnershipKind.Owned, type: f.Ticket));
        var split = new TupleDeconstructionStatement([n, t], Literal(Tuple(f.Int32, f.Ticket), HandBuiltModel.Literal(f.Int32, 3L), New(f.Ticket)));
        var body = HandBuiltModel.Block(split, Run(Pass(burn, Ref(t))));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(t));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ANonCopyableOwnedStructIsNeverAnInferredBorrow()
    {
        var a = Local("a", f.Margin, OwnershipKind.Owned);
        var view = Local("view", f.Margin, infers: true);
        var peek = Static("Peek", f.Void, Declared("m", OwnershipKind.Frozen, type: f.Margin));
        var body = HandBuiltModel.Block(Declare(a, New(f.Margin)), Declare(view, Ref(a)), Run(Pass(peek, Ref(view))), Run(Pass(peek, Ref(a))));

        Assert.Equal(ThisTier.Frozen, LocalOwnership.For(body).Of(view));
    }

    [Fact]
    public void AMemberThatLendsThisThroughALocalNeedsThatTier()
    {
        var me = Local("me", f.Engine, infers: true);
        var tune = f.Body(f.Engine, "Tune", null, Declare(me, This(f.Engine)), Run(CallOn(Ref(me), f.Rev)));

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(tune));
    }

    [Theory]
    [InlineData("lends this to a borrowed parameter", false)]
    [InlineData("reads through an alias of this", false)]
    [InlineData("hands this to an owned parameter", true)]
    [InlineData("hands an alias of this to an owned parameter", true)]
    public void AConstructionRetainsThisOnlyWhereItsConstructorHandsItOut(string constructor, bool retains)
    {
        var engine = Class("Gauge", new MemberModifiers { IsOwned = true });
        var me = Local("me", engine, infers: true);
        var lend = Static("Inspect", f.Void, Declared("g", OwnershipKind.Borrowed, type: engine));
        var keep = Static("Hold", f.Void, Declared("g", OwnershipKind.Owned, type: engine));
        var statements = constructor switch
        {
            "lends this to a borrowed parameter" => new Statement[] { Run(Pass(lend, This(engine))) },
            "reads through an alias of this" => [Declare(me, This(engine)), Run(Pass(lend, Ref(me)))],
            "hands this to an owned parameter" => [Run(Pass(keep, This(engine)))],
            _ => [Declare(me, This(engine)), Run(Pass(keep, Ref(me)))],
        };
        var make = new Constructor("Gauge", f.Void, [], DeclarationFragments.Public) { DeclaringType = engine, Body = HandBuiltModel.Block(statements) };
        engine.ConstructorsList.Add(make);

        Assert.Equal(retains, LocalOwnership.Retains(new NewExpression(HandBuiltModel.Node(), engine, [], make, [], [])));
    }

    [Fact]
    public void AValueAWithScopeOwnsIsReleasedAtItsEnd()
    {
        var conn = Class("Conn", new MemberModifiers { IsOwned = true });
        var drop = f.Body(conn, "Drop", null);
        var use = f.Method(conn, "Use", ThisTier.ReadonlyRef);
        var c = Local("c", conn, infers: true);
        var body = HandBuiltModel.Block(Declare(c, New(conn)), new WithBlockStatement(Ref(c), HandBuiltModel.Block()), Run(CallOn(Ref(c), use)));

        Assert.NotNull(drop);
        Assert.Equal(["MIST0227"], f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }

    private LocalVariable Lease(string name, OwnershipKind tier)
    {
        return Bound(Declared(name, tier));
    }

    private Parameter Declared(string name, OwnershipKind ownership, bool isRef = false, ProgramModel.Contracts.Types.IMistType? type = null)
    {
        return new Parameter(name, type ?? f.Engine, new ParameterModifier(false, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private Method Keep()
    {
        return Static("Keep", f.Void, Declared("e", OwnershipKind.Owned));
    }

    private static CloneExpression Into(LocalVariable into, Expression source, LocalVariable? from = null)
    {
        return new CloneExpression(source.Node, source) { PendingInto = into, PendingFrom = from };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}