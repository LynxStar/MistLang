using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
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

/// <summary>
/// What the other rules make of a tier the declaration rules refuse (ownership-v3 Requirements 1.4, 1.7, 3.1 and 3.4): each
/// judges the tier as it is written, and a call is judged against the parameter as it is declared.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefusedTierSilenceTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AnOwnedLocalOfAnOrdinaryTypeIsBareRefProtectedButNeverMoved()
    {
        var c = Written("c", f.Counter, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Declared("k", f.Counter, OwnershipKind.Unrestricted));
        var bump = Static("Bump", f.Void, Declared("k", f.Counter, OwnershipKind.Unrestricted, isRef: true));
        var sink = Static("Sink", f.Void, Declared("k", f.Counter, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(c, New(f.Counter)),
            Run(Call(keep, Ref(c))), Run(Call(bump, Ref(c))), Run(Call(sink, Ref(c))), Run(CallOn(Ref(c), f.Bump)));

        Assert.Equal(["MIST0509"], AllOwnershipRules(body).Select(found => found.Number.Value));
    }

    [Fact]
    public void ASharedValuePassedToAnOwnedParameterOfAnOrdinaryTypeIsJudgedAtEachCall()
    {
        var x = new LocalVariable("x", f.Counter);
        var take = Static("Take", f.Void, Declared("c", f.Counter, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Declare(x, New(f.Counter)), Run(Call(take, Ref(x))), Run(Call(take, Ref(x))));

        Assert.Equal(["MIST0264", "MIST0264"], AllOwnershipRules(body).Select(found => found.Number.Value));
    }

    [Fact]
    public void AFrozenOrdinaryParameterStoredInAFieldIsALeaseThatEscapes()
    {
        var cache = Class("Cache", default);
        var held = Hold(cache, "Held", f.Counter);
        var xs = Bound(Declared("xs", f.Counter, OwnershipKind.Frozen));
        var keep = new Method("Keep", f.Void, [xs.Parameter!], DeclarationFragments.Public) { DeclaringType = cache };
        var body = HandBuiltModel.Block(Run(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), held), Ref(xs, 37))));

        Assert.Equal("MIST0508", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body, owner: cache, member: keep)).Number.Value);
    }

    [Fact]
    public void AnOwnedValueGivenToAnUntieredParameterIsJudgedAtThatParameterAsDeclared()
    {
        var t = Written("t", f.Ticket, OwnershipKind.Owned);
        var inspect = Static("Inspect", f.Void, Declared("t", f.Ticket, OwnershipKind.Unrestricted));
        var finish = Static("Finish", f.Void, Declared("t", f.Ticket, OwnershipKind.Owned));
        var frozen = Written("lease", f.Ticket, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(
            Declare(t, New(f.Ticket)), Run(Call(inspect, Ref(t))), Run(Call(inspect, Ref(t))),
            HandBuiltModel.Block(Declare(frozen, Ref(t)), Run(Call(inspect, Ref(frozen)))),
            Run(Call(finish, Ref(t))));

        Assert.Equal(["MIST0229"], AllOwnershipRules(body).Select(found => found.Number.Value));
    }

    [Fact]
    public void AnOwnedResultOfAnOrdinaryTypeIsJudgedAsAnOwnedReturn()
    {
        var cache = Class("Cache", default);
        var items = Hold(cache, "Items", f.Counter);
        var snapshot = new Method("Snapshot", f.Counter, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = cache,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = DeclarationFragments.Returning(Access(This(cache), items, 40)),
        };
        cache.MethodsList.Add(snapshot);

        var found = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), snapshot.Body, [cache], cache, snapshot));

        Assert.Equal(("MIST0263", 40), (found.Number.Value, Assert.IsType<SourceRange>(found.Location).Offset));
    }

    [Fact]
    public void AnUntieredOwnedValueResultIsRefusedWhereItsCallersNeedOwnershipOrALease()
    {
        var make = new Method("Make", f.Engine, [], DeclarationFragments.Public with { IsStatic = true }) { DeclarationNode = HandBuiltModel.Node(37) };
        var lend = Static("Lend", f.Void, Declared("e", f.Engine, OwnershipKind.Borrowed));
        var mine = Written("mine", f.Engine, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(mine, Call(make)), Run(Call(lend, Call(make))));

        Assert.Equal(["MIST0230", "MIST0264"], AllOwnershipRules(body).Select(found => found.Number.Value).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("untiered", "MIST0230 MIST0230 MIST0231")]
    [InlineData("bare ref", "MIST0230 MIST0230 MIST0231")]
    [InlineData("ref frozen", "MIST0230 MIST0231")]
    public void AnOwnedValueParameterWithNoTierIsJudgedAtTheTierItGives(string spelling, string expected)
    {
        var e = Bound(spelling switch
        {
            "untiered" => Declared("e", f.Engine, OwnershipKind.Unrestricted),
            "bare ref" => Declared("e", f.Engine, OwnershipKind.Unrestricted, isRef: true),
            _ => Declared("e", f.Engine, OwnershipKind.Frozen, isRef: true, refFirst: true),
        });
        var lend = Static("Lend", f.Void, Declared("e", f.Engine, OwnershipKind.Borrowed));
        var freeze = Static("Freeze", f.Void, Declared("e", f.Engine, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(e), f.Rev)), Run(Call(lend, Ref(e))), Run(Call(freeze, Ref(e))));

        Assert.Equal(expected.Split(' '), AllOwnershipRules(body).Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Fact]
    public void AnUntieredOwnedValueParameterReturnedOwnedIsJudgedAtTheReturn()
    {
        var e = Bound(Declared("e", f.Engine, OwnershipKind.Unrestricted));
        var pass = new Method("Pass", f.Engine, [e.Parameter!], DeclarationFragments.Public with { IsStatic = true, IsOwned = true })
        {
            DeclarationNode = HandBuiltModel.Node(30),
            Body = DeclarationFragments.Returning(Ref(e, 37)),
        };

        Assert.Equal("MIST0263", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), pass.Body, member: pass)).Number.Value);
    }

    [Fact]
    public void AnUntargetedLambdasOwnedValueParameterGivesEveryAccessItsBodyAsksFor()
    {
        var e = new LocalVariable("e", f.Engine);
        var lend = Static("Lend", f.Void, Declared("e", f.Engine, OwnershipKind.Borrowed));
        var takes = f.Model.Interner.GetOrCreateFunctionType([f.Engine], f.Void, false);
        var lambda = new LambdaExpression(
            HandBuiltModel.Node(37), [e], null, HandBuiltModel.Block(Run(CallOn(Ref(e), f.Rev)), Run(Call(lend, Ref(e)))), false, takes);
        var body = HandBuiltModel.Block(Run(lambda));

        Assert.Empty(AllOwnershipRules(body));
    }

    [Fact]
    public void AnOrdinaryReceiverRaisesNoThisTierMismatch()
    {
        var grow = f.Method(f.Counter, "Grow", ThisTier.Borrowed);
        var c = Bound(Declared("c", f.Counter, OwnershipKind.Frozen));
        var plain = new LocalVariable("p", f.Counter);
        var body = HandBuiltModel.Block(Run(CallOn(Ref(c), grow)), Declare(plain, New(f.Counter)), Run(CallOn(Ref(plain), grow)));

        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void AnOrdinaryArgumentRaisesNoIncompatibleLend()
    {
        var lend = Static("Lend", f.Void, new Parameter("c", f.Counter, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var c = Bound(Declared("c", f.Counter, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Run(Call(lend, Ref(c))));

        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void AnOwnedValuePassedToAMisorderedRefOwnedParameterIsMoved()
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var steal = Static("Steal", f.Void, Declared("e", f.Engine, OwnershipKind.Owned, isRef: true, refFirst: true));
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(Call(steal, Ref(e))), Run(CallOn(Ref(e, 37), f.Rev)));

        var moved = Assert.Single(AllOwnershipRules(body));
        Assert.Equal("MIST0227", moved.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(moved.Location).Offset);
    }

    [Theory]
    [InlineData("a borrowed parameter of an abstract type")]
    [InlineData("a frozen local of an abstract type")]
    public void AnOwnedValueHandedToADestinationWhoseTierIsRefusedIsReportedAtTheTierAndAsAHandOut(string destination)
    {
        var shape = new AbstractType("IShape", "Probe", new Scope(null), null, null);
        f.Engine.BaseAbstractTypes.Add(shape);
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var view = new ImplicitConversionExpression(HandBuiltModel.Node(), Ref(e), shape, []);
        var look = new Method("Look", f.Void, [Declared("s", shape, OwnershipKind.Borrowed)], DeclarationFragments.Public) { Body = HandBuiltModel.Block() };
        var body = destination == "a borrowed parameter of an abstract type"
            ? HandBuiltModel.Block(new LocalFunctionStatement(look, []), Declare(e, New(f.Engine)), Run(new InvocationExpression(HandBuiltModel.Node(), new FunctionReferenceExpression(HandBuiltModel.Node(), null, look, f.Void), [view], f.Void, look, [shape])))
            : HandBuiltModel.Block(Declare(e, New(f.Engine)), Declare(Written("s", shape, OwnershipKind.Frozen), view));

        List<Diagnostic> found = [.. f.Model.Analyze(new DeclarationTierAnalyzer(), body), .. AllOwnershipRules(body)];

        Assert.Equal(["MIST0554", "MIST0486"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AnOwnedValuePassedByBareRefToADotNetParameterIsStillRefused()
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var native = new Method("Exchange", f.Void, [Parameter("location", f.Engine, OwnershipKind.Unrestricted, isRef: true)], new MemberModifiers { IsStatic = true, IsClrProjected = true });
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(Call(native, Ref(e, 37))));

        Assert.Equal("MIST0509", Assert.Single(f.Model.Analyze(new TierAnalyzer(), body)).Number.Value);
    }

    private IReadOnlyList<Diagnostic> AllOwnershipRules(Block body)
    {
        return
        [
            .. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new EscapeAnalyzer(), body),
            .. f.Model.Analyze(new HandOutAnalyzer(), body), .. f.Model.Analyze(new ClrBoundaryAnalyzer(), body),
        ];
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership, bool isRef = false, bool refFirst = false)
    {
        return new Parameter(name, type, new ParameterModifier(false, isRef, ownership))
        {
            DeclarationNode = DeclarationFragments.At<ParameterNode>(37),
            RefPrecedesOwnership = refFirst,
        };
    }

    private static LocalVariable Written(string name, IMistType type, OwnershipKind ownership)
    {
        return new LocalVariable(name, type) { Ownership = ownership, WrittenOwnership = ownership, DeclarationNode = HandBuiltModel.Node(37) };
    }
}