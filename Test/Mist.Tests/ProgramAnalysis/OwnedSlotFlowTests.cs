using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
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
        var body = HandBuiltModel.Block(
            Declare(p, New(f.Rig)),
            Declare(first, Access(Ref(p), f.First)),
            Run(CallOn(Ref(first), f.Rev, 0, HandBuiltModel.Literal(f.Int32, 1L))),
            Run(Call(finish, Ref(p, 37))));

        Assert.True(LocalOwnership.For(body).Of(first) <= ThisTier.Borrowed);
        Assert.Contains(Analyze(new OwnershipAnalyzer(), body), diagnostic => diagnostic.Number.Value == "MIST0234");
    }

    [Fact]
    public void ALocalValuedAtAFieldOfALinearValueIsNeverItsOwner()
    {
        var p = Local("p", f.Rig, infers: true);
        var first = Local("first", f.Engine, infers: true);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(p, New(f.Rig)),
            Declare(first, Access(Ref(p), f.First)),
            Run(Call(keep, Ref(first, 37))));

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(body).Of(first));
        Assert.Contains(Analyze(new OwnershipAnalyzer(), body), diagnostic => diagnostic.Number.Value == "MIST0264");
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
    public void ADeclaredOwnedOrdinaryLocalStaysTrackedUntilTheDeclarationRules()
    {
        var c = Local("c", f.Counter, OwnershipKind.Owned);
        var sink = Static("Sink", f.Void, Parameter("c", f.Counter, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Declare(c, New(f.Counter)), Run(Call(sink, Ref(c))), Run(CallOn(Ref(c, 37), f.Bump)));

        Assert.Equal("MIST0227", Assert.Single(Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AnUntieredOwnedValuePassedByBareRefIsRefused()
    {
        var e = Local("e", f.Engine, infers: true);
        var bare = Static("Bare", f.Void, Parameter("e", f.Engine, OwnershipKind.Unrestricted, isRef: true));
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

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, Block body, MistType? owner = null, object? member = null)
    {
        return f.Model.Analyze(analyzer, body, f.Types, owner, member);
    }
}