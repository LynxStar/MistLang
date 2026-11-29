using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedSlotFlowTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AStoreIntoATupleElementMovesItsSource()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(e, New(f.Engine)),
            Declare(pair, Literal(pairType, New(f.Engine), HandBuiltModel.Literal(f.Int32, 1L))),
            Run(Assign(Access(Ref(pair), pairType.PositionalFields[0]), Ref(e))),
            Run(Call(keep, Ref(e, 37))));

        Assert.Equal("MIST0227", Assert.Single(Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void ALeaseOfAFieldOfALinearValueKeepsItsHolderFromMoving()
    {
        var p = Local("p", f.Rig, infers: true);
        var first = Local("first", f.Engine, infers: true);
        var finish = Static("Finish", f.Void, Parameter("p", f.Rig, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(
            Declare(p, New(f.Rig)),
            Declare(first, Access(Ref(p), f.First)),
            Run(Call(look, Ref(first))),
            Run(Call(finish, Ref(p, 37))));

        Assert.Equal(ThisTier.Frozen, LocalOwnership.For(body).Of(first));
        Assert.Equal("MIST0234", Assert.Single(AnalyzeTiersAndOwnership(body)).Number.Value);
    }

    [Fact]
    public void ALeaseOfAFieldOfALinearValueIsBorrowedWhileItsHolderIsUnused()
    {
        var p = Local("p", f.Rig, infers: true);
        var first = Local("first", f.Engine, infers: true);
        var finish = Static("Finish", f.Void, Parameter("p", f.Rig, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(p, New(f.Rig)),
            HandBuiltModel.Block(Declare(first, Access(Ref(p), f.First)), Run(CallOn(Ref(first), f.Rev, 0, HandBuiltModel.Literal(f.Int32, 1L)))),
            Run(Call(finish, Ref(p, 37))));

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(first));
        Assert.Empty(AnalyzeTiersAndOwnership(body));
    }

    [Fact]
    public void ALocalValuedAtAFieldOfALinearValueAndClonedIntoAnOwnerIsNeverItsOwner()
    {
        var p = Local("p", f.Rig, infers: true);
        var first = Local("first", f.Engine, infers: true);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], new MemberModifiers { IsOwned = true, Accessibility = Accessibility.Public }) { DeclaringType = f.Engine });
        var lent = Ref(first, 37);
        var body = HandBuiltModel.Block(
            Declare(p, New(f.Rig)),
            Declare(first, Access(Ref(p), f.First)),
            Run(Call(keep, new CloneExpression(lent.Node, lent))));

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(first));
        Assert.Empty(AnalyzeTiersAndOwnership(body));
    }

    [Theory]
    [InlineData("linear", "owned local", OwnershipKind.Frozen)]
    [InlineData("linear", "owned local", OwnershipKind.Borrowed)]
    [InlineData("linear", "borrowed parameter", OwnershipKind.Frozen)]
    [InlineData("linear", "borrowed parameter", OwnershipKind.Borrowed)]
    [InlineData("affine", "owned local", OwnershipKind.Frozen)]
    [InlineData("affine", "owned local", OwnershipKind.Borrowed)]
    [InlineData("affine", "borrowed parameter", OwnershipKind.Frozen)]
    [InlineData("affine", "borrowed parameter", OwnershipKind.Borrowed)]
    [InlineData("unmarked subclass", "owned local", OwnershipKind.Frozen)]
    [InlineData("unmarked subclass", "owned local", OwnershipKind.Borrowed)]
    [InlineData("unmarked subclass", "borrowed parameter", OwnershipKind.Frozen)]
    [InlineData("unmarked subclass", "borrowed parameter", OwnershipKind.Borrowed)]
    public void AFieldOfANewlyOwnedTypeIsLentForACallAtItsHoldersTier(string shape, string holding, OwnershipKind tier)
    {
        var (holder, field) = NewSlot(shape);
        var lend = Static("Lend", f.Void, Parameter("e", f.Engine, tier));
        var h = holding == "owned local" ? Local("h", holder, OwnershipKind.Owned) : Bound(Parameter("h", holder, OwnershipKind.Borrowed));
        var body = holding == "owned local"
            ? HandBuiltModel.Block(Declare(h, New(holder)), Run(Call(lend, Access(Ref(h), field))))
            : HandBuiltModel.Block(Run(Call(lend, Access(Ref(h), field))));

        Assert.Empty(Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void AFieldOfANewlyOwnedTypeReachedThroughAFrozenHolderIsNotLentBorrowed()
    {
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        var h = Bound(Parameter("h", f.Rig, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Run(Call(tune, Access(Ref(h), f.First, 37))));

        Assert.Equal("MIST0230", Assert.Single(Analyze(new TierAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, true)]
    public void AFieldOfADeclaredOwnedTypeIsLentAtItsHoldersOwnTier(OwnershipKind holding, bool refused)
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var main = Hold(car, "Main", f.Engine);
        var grow = Static("Grow", f.Void, Parameter("p", f.Engine, OwnershipKind.Borrowed));
        var c = holding == OwnershipKind.Owned ? Local("c", car, OwnershipKind.Owned) : Bound(Parameter("c", car, holding));
        var call = Run(Call(grow, Access(Ref(c), main, 37)));
        var body = holding == OwnershipKind.Owned ? HandBuiltModel.Block(Declare(c, New(car)), call) : HandBuiltModel.Block(call);

        Assert.Equal(refused ? ["MIST0230"] : [], Analyze(new TierAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("owned", false)]
    [InlineData("borrowed", false)]
    [InlineData("frozen", true)]
    [InlineData("readonly ref", true)]
    public void AFieldOfADeclaredOwnedTypeIsAReceiverAtItsHoldersOwnTier(string holding, bool refused)
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var main = Hold(car, "Main", f.Engine);
        var c = holding switch
        {
            "owned" => Local("c", car, OwnershipKind.Owned),
            "borrowed" => Bound(Parameter("c", car, OwnershipKind.Borrowed)),
            "frozen" => Bound(Parameter("c", car, OwnershipKind.Frozen)),
            _ => new LocalVariable("c", car) { IsRef = true, IsReadonly = true, Parameter = new Parameter("c", car, new ParameterModifier(true, true, OwnershipKind.Unrestricted)) },
        };
        var call = Run(CallOn(Access(Ref(c), main), f.Rev, 37));
        var body = holding == "owned" ? HandBuiltModel.Block(Declare(c, New(car)), call) : HandBuiltModel.Block(call);

        Assert.Equal(refused ? ["MIST0231"] : [], Analyze(new TierAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("unmarked subclass")]
    public void ABareFieldOfANewlyOwnedTypeIsAReceiverAtTheTierOfThis(string shape)
    {
        var (holder, field) = NewSlot(shape);
        var twice = f.Body(holder, "Twice", null, Run(CallOn(Read(field), f.Rev)));

        Assert.Empty(Analyze(new TierAnalyzer(), twice.Body!, holder, twice));
        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(twice));
    }

    [Fact]
    public void AnOwnedValueStoredThroughARefLocalIntoANewOwningSlotMovesIntoIt()
    {
        var n = Bound(Parameter("n", f.Engine, OwnershipKind.Owned));
        var r = new LocalVariable("r", f.Engine) { IsRef = true };
        var swap = new Method("Swap", f.Void, [n.Parameter!], DeclarationFragments.Public)
        {
            DeclaringType = f.Rig,
            Body = HandBuiltModel.Block(Declare(r, Access(This(f.Rig), f.First)), Run(Assign(Ref(r), Ref(n)))),
        };
        f.Rig.MethodsList.Add(swap);

        Assert.Empty(Analyze(new OwnershipAnalyzer(), swap.Body!, f.Rig, swap));
    }

    [Theory]
    [InlineData("unmarked subclass")]
    [InlineData("tuple")]
    public void ALeaseStoredThroughARefLocalIntoANewOwningSlotIsRefusedOnceAsAnUnownedSource(string shape)
    {
        var x = Bound(Parameter("x", f.Engine, OwnershipKind.Borrowed));
        var r = new LocalVariable("r", f.Engine) { IsRef = true };
        var pairType = Tuple(f.Engine, f.Int32);
        var t = Local("t", pairType, OwnershipKind.Owned);
        var d = Bound(Parameter("d", f.Dog, OwnershipKind.Borrowed));
        var body = shape == "tuple"
            ? HandBuiltModel.Block(
                Declare(t, Literal(pairType, New(f.Engine), HandBuiltModel.Literal(f.Int32, 1L))),
                Declare(r, Access(Ref(t), pairType.PositionalFields[0])),
                Run(Assign(Ref(r), Ref(x, 37))))
            : HandBuiltModel.Block(Declare(r, Access(Ref(d), f.Collar)), Run(Assign(Ref(r), Ref(x, 37))));

        Assert.Equal(["MIST0508", "MIST0264"], Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("through a member")]
    [InlineData("through a helper")]
    public void ACallThatLendsAnOwnedFieldOfThisBorrowedCannotReplaceAFieldBeneathAFrozenLease(string route)
    {
        var part = Class("Part", new MemberModifiers { IsOwned = true });
        var gear = Hold(part, "G", f.Engine);
        var reset = f.Method(part, "Reset", ThisTier.Borrowed);
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var held = Hold(car, "P", part);
        var resetPart = Static("ResetPart", f.Void, Parameter("p", part, OwnershipKind.Borrowed));
        var nested = f.Body(car, "Nested", null, Run(route == "through a member" ? CallOn(Access(This(car), held), reset) : Call(resetPart, Access(This(car), held))));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var c = Local("c", car, OwnershipKind.Owned);
        var g = Local("g", f.Engine, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(
            Declare(c, New(car)),
            Declare(g, Access(Access(Ref(c), held), gear)),
            Run(CallOn(Ref(c), nested, 37)),
            Run(Call(look, Ref(g))));

        Assert.Equal("MIST0235", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body, [.. f.Types, part, car])).Number.Value);
    }

    [Fact]
    public void ACallThatLendsThisCannotReplaceAFrozenField()
    {
        var touch = Static("Touch", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed));
        var reset = f.Body(f.Rig, "Reset", null, Run(Call(touch, This(f.Rig))));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var p = Local("p", f.Rig, OwnershipKind.Owned);
        var first = Local("first", f.Engine, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(
            Declare(p, New(f.Rig)),
            Declare(first, Access(Ref(p), f.First)),
            Run(CallOn(Ref(p), reset, 37)),
            Run(Call(look, Ref(first))));

        Assert.Equal("MIST0235", Assert.Single(Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AFrozenOwnedStructCannotCallAMemberThatWritesIt()
    {
        var rig = new StructType("Rig2", "Probe", new Scope(null), null, DeclarationFragments.At<Generated.BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        _ = Hold(rig, "R", f.Engine);
        var swap = f.Method(rig, "Swap", ThisTier.Borrowed);
        var r = Bound(Parameter("r", rig, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(r), swap, 37)));

        Assert.Equal("MIST0231", Assert.Single(Analyze(new TierAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AnUntieredOwnedValuePassedByBareRefIsRefused()
    {
        var e = Local("e", f.Engine, infers: true);
        var bare = new Method("Bare", f.Void, [Parameter("e", f.Engine, OwnershipKind.Unrestricted, isRef: true)], new MemberModifiers { IsStatic = true, IsClrProjected = true });
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(Call(bare, Ref(e, 37))));

        var diagnostic = Assert.Single(Analyze(new TierAnalyzer(), body));
        Assert.Equal("MIST0509", diagnostic.Number.Value);
        Assert.Contains("owned value 'e'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AChainArgumentFillingAnOwnedParameterMovesItsSource()
    {
        var target = new Constructor("Hull", f.Engine, [Parameter("e", f.Engine, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = f.Engine };
        var e = Bound(Parameter("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(e, 37), f.Rev, 37, HandBuiltModel.Literal(f.Int32, 1L))));
        var constructor = new Constructor("Hull", f.Engine, [e.Parameter!], DeclarationFragments.Public) { DeclaringType = f.Engine, Body = body };
        constructor.ChainArgumentsList.Add(Ref(e));
        constructor.ChainedConstructor = target;

        Assert.Equal("MIST0227", Assert.Single(Analyze(new OwnershipAnalyzer(), body, f.Engine, constructor)).Number.Value);
    }

    [Fact]
    public void AChainArgumentFillingABorrowedParameterLeavesItsSourceLive()
    {
        var target = new Constructor("Hull", f.Engine, [Parameter("e", f.Engine, OwnershipKind.Borrowed)], DeclarationFragments.Public) { DeclaringType = f.Engine };
        var e = Bound(Parameter("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(e, 37), f.Rev, 37, HandBuiltModel.Literal(f.Int32, 1L))));
        var constructor = new Constructor("Hull", f.Engine, [e.Parameter!], DeclarationFragments.Public) { DeclaringType = f.Engine, Body = body };
        constructor.ChainArgumentsList.Add(Ref(e));
        constructor.ChainedConstructor = target;

        Assert.Empty(Analyze(new OwnershipAnalyzer(), body, f.Engine, constructor));
    }

    [Fact]
    public void AnOwnedStructCopiedIntoAPlainLocalMoves()
    {
        var m = Local("m", f.Margin, OwnershipKind.Owned);
        var look = Static("Look", f.Void, Parameter("m", f.Margin, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Declare(m, New(f.Margin)), Declare(Local("q", f.Margin), Ref(m)), Run(Call(look, Ref(m, 37))));

        Assert.Equal("MIST0227", Assert.Single(Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("subclass")]
    [InlineData("tuple")]
    public void ACopyableValueStoredIntoAnOwningSlotIsAdmitted(string shape)
    {
        var (body, owner, member) = shape switch
        {
            "linear" => Member(f.Ticket, Run(Assign(Access(This(f.Ticket), f.Id), Access(This(f.Ticket), f.Original)))),
            "subclass" => Rename(),
            _ => TupleCopy(),
        };

        Assert.Empty(Analyze(new OwnershipAnalyzer(), body, owner, member));
    }

    [Fact]
    public void PassingACopyOfAnOwnedFieldNeedsNoTierOfThis()
    {
        var project = Static("Project", f.Int32, Parameter("amount", f.Int32, OwnershipKind.Owned));
        var preview = f.Body(f.Engine, "Preview", ThisTier.Frozen, new ReturnStatement(Call(project, Access(This(f.Engine), f.Rpm)), f.Int32));

        Assert.Empty(Analyze(new TierAnalyzer(), preview.Body!, f.Engine, preview));
        Assert.Empty(Analyze(new OwnershipAnalyzer(), preview.Body!, f.Engine, preview));
    }

    private (Block Body, MistType Owner, Method Member) Member(ClassType owner, params Statement[] statements)
    {
        var method = f.Body(owner, "Touch", null, statements);
        return (method.Body!, owner, method);
    }

    private (Block Body, MistType Owner, Method Member) Rename()
    {
        var other = Bound(Parameter("other", f.Dog, OwnershipKind.Borrowed));
        var rename = new Method("Rename", f.Void, [other.Parameter!], DeclarationFragments.Public)
        {
            DeclaringType = f.Dog,
            Body = HandBuiltModel.Block(Run(Assign(Access(This(f.Dog), f.Age), Access(Ref(other), f.Age)))),
        };
        f.Dog.MethodsList.Add(rename);
        return (rename.Body!, f.Dog, rename);
    }

    private (Block Body, MistType? Owner, object? Member) TupleCopy()
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var next = Local("next", pairType, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(
            Declare(pair, Literal(pairType, New(f.Engine), HandBuiltModel.Literal(f.Int32, 0L))),
            Declare(next, Literal(pairType, New(f.Engine), HandBuiltModel.Literal(f.Int32, 5L))),
            Run(Assign(Access(Ref(pair), pairType.PositionalFields[1]), Access(Ref(next), pairType.PositionalFields[1]))));
        return (body, null, null);
    }

    private (ClassType Holder, Field Field) NewSlot(string shape)
    {
        return shape switch
        {
            "linear" => (f.Rig, f.First),
            "affine" => (f.Pass, f.Held),
            _ => (f.Dog, f.Collar),
        };
    }

    private IReadOnlyList<Diagnostic> AnalyzeTiersAndOwnership(Block body)
    {
        return [.. Analyze(new OwnershipAnalyzer(), body), .. Analyze(new TierAnalyzer(), body)];
    }

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, Block body, MistType? owner = null, object? member = null)
    {
        return f.Model.Analyze(analyzer, body, f.Types, owner, member);
    }
}