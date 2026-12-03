using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class SignaturePassContextTests
{
    private readonly SignatureFragments s = new();
    private readonly UsesFragments u;
    private readonly ContextRead[] reading;
    private readonly ContextRead[] changing;

    public SignaturePassContextTests()
    {
        u = s.U;
        reading = [new ContextRead(s.N.Conn, Holder.Frozen)];
        changing = [new ContextRead(s.N.Conn, Holder.Borrowed)];
    }

    [Fact]
    public void AMemberThatDeclaresAClauseReadsItFrozenAndBorrowedWhereItsBodyChangesTheValue()
    {
        var signatures = s.Solve().Signatures;

        Assert.Equal(reading, signatures.Of(s.Fetch).Reads);
        Assert.Equal(changing, signatures.Of(s.Bump).Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadIsCarriedThroughTwoCallsAtTheTierTheReadingMemberNeeds(bool changes)
    {
        var relays = Block();
        var top = s.Static("Top", relays);
        var middle = s.Static("Middle", Block(Calls(changes ? s.Bump : s.Fetch)));
        relays.Statements = [Calls(middle)];

        var signatures = s.Solve().Signatures;

        Assert.Equal(changes ? changing : reading, signatures.Of(middle).Reads);
        Assert.Equal(changes ? changing : reading, signatures.Of(top).Reads);
    }

    [Fact]
    public void AReadMadeUnderAWithScopeOfTheCallingMemberIsNotThatMembersReadNorItsCallers()
    {
        var p = LendFragments.Parameter("p", s.N.Conn, LendFragments.Tier("owned"));
        var middle = s.Static("Middle", Block(NestedFragments.With(UsesFragments.Ref(p), null, Calls(s.Bump))), p.Parameter!);
        var top = s.Static("Top", Block(Calls(middle, null, UsesFragments.New(s.N.Conn, null, []))));

        var signatures = s.Solve().Signatures;

        Assert.Empty(signatures.Of(middle).Reads);
        Assert.Empty(signatures.Of(top).Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractMemberReadsTheSumOfWhatItsFillersRead(bool oneChanges)
    {
        var job = s.Typed(new AbstractType("IJob", "Probe", new Scope(null), null, null));
        var slot = s.Method(job, "Work", u.F.Int32, null);
        var quiet = s.Typed(Class("Quiet"));
        var loud = s.Typed(Class("Loud"));
        quiet.BaseAbstractTypes.Add(job);
        loud.BaseAbstractTypes.Add(job);
        _ = s.Method(quiet, "Work", u.F.Int32, Block(Calls(s.Fetch)));
        _ = s.Method(loud, "Work", u.F.Int32, Block(oneChanges ? [Calls(s.Bump)] : []));
        var rate = s.Property(job, "Rate", getter: null);
        _ = s.Property(quiet, "Rate", Block(Calls(s.Fetch)));

        var signatures = s.Solve().Signatures;

        Assert.Equal(oneChanges ? changing : reading, signatures.Of(slot).Reads);
        Assert.Equal(reading, signatures.OfGetter(rate).Reads);
    }

    [Fact]
    public void AConstructorReadsWhatItsFieldInitializersAndTheBaseConstructorItRunsUnwrittenRead()
    {
        var box = s.Owned("Box");
        _ = s.Initialized(box, "Seed", UsesFragments.Call(s.Fetch, null));
        var made = s.Constructor(box);
        var crate = s.Owned("Crate", box);
        var derived = s.Constructor(crate);
        var tray = s.Owned("Tray");
        _ = s.Initialized(tray, "Seed", UsesFragments.Call(s.Bump, null));
        var bare = s.Constructor(s.Owned("Bare"));

        var signatures = s.Solve().Signatures;

        Assert.Equal(reading, signatures.Of(made).Reads);
        Assert.Equal(reading, signatures.Of(derived).Reads);
        Assert.Equal(changing, signatures.Of(tray).Reads);
        Assert.Empty(signatures.Of(bare).Reads);
        Assert.Equal(ThisTier.None, signatures.Of(made).Level);
    }

    [Fact]
    public void ADeclaredDropHasASignatureLikeAnyMemberAndAnOwnedParameterTheBodyNeverNamesStillEndsWhereItsMemberExits()
    {
        var latch = s.Owned("Latch");
        var drop = s.Method(latch, "Drop", u.F.Int32, Block(Calls(s.Fetch)));
        var takes = s.Static("Takes", Block(), UsesFragments.Taking("owned", latch));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.ReadonlyRef, reading[0]), (signatures.Of(drop).Level, Assert.Single(signatures.Of(drop).Reads)));
        Assert.Equal(reading, signatures.Of(takes).Reads);
    }

    [Fact]
    public void ADerivedCloneNeedsReadonlyRefStatesNoPromiseReturnsAFreshValueAndReadsWhatTheClonesItCallsRead()
    {
        var part = s.Owned("Part");
        var copies = s.Method(part, "Clone", part, Block(Calls(s.Fetch), new ReturnStatement(UsesFragments.New(part, null, []), part)));
        _ = OwnedSlotFragments.Hold(u.Gauge, "Fitted", part);
        u.Gauge.DerivedClone = new Method("Clone", u.Gauge, [], default) { DeclaringType = u.Gauge, IsDerivedClone = true };

        var signatures = s.Solve().Signatures;
        var derived = signatures.Of(u.Gauge.DerivedClone);

        Assert.Equal((ThisTier.ReadonlyRef, true, false), (derived.Level, derived.ReturnsFresh, derived.Readonly));
        Assert.Equal(reading, signatures.Of(copies).Reads);
        Assert.Equal(reading, derived.Reads);
    }

    [Fact]
    public void EveryReturnIsFreshStartsTrueAndFallsThroughAChainOfMembersThatReturnACallOfOneThatIsNot()
    {
        Method returning(string name, Expression value)
        {
            return s.Method(u.Gauge, name, u.F.Engine, Block(new ReturnStatement(value, u.F.Engine)));
        }

        var twice = returning("Twice", Literal(u.F.Int32, 0L));
        var relays = twice.Body!;
        var make = returning("Make", UsesFragments.New(u.F.Engine, null, []));
        var wrap = returning("Wrap", UsesFragments.Call(make, s.This));
        var pass = returning("Pass", Literal(u.F.Int32, 0L));
        var leak = returning("Leak", OwnedSlotFragments.Access(s.This, u.Inner));
        pass.Body!.Statements = [new ReturnStatement(UsesFragments.Call(leak, s.This), u.F.Engine)];
        relays.Statements = [new ReturnStatement(UsesFragments.Call(pass, s.This), u.F.Engine)];
        var nothing = s.On("Nothing");

        var solved = s.Solve();
        var signatures = solved.Signatures;

        Assert.Equal((true, true), (signatures.Of(make).ReturnsFresh, signatures.Of(wrap).ReturnsFresh));
        Assert.Equal((false, false, false), (signatures.Of(leak).ReturnsFresh, signatures.Of(pass).ReturnsFresh, signatures.Of(twice).ReturnsFresh));
        Assert.False(signatures.Of(nothing).ReturnsFresh);
        Assert.Equal(4, solved.Falling);
    }

    [Fact]
    public void WhatTheBodyCheckIsHandedSaysHowEachKindOfBodyHoldsThisAndWhichRootIsItsBody()
    {
        var p = LendFragments.Parameter("p", u.F.Engine, LendFragments.Tier("owned"));
        var unused = UsesFragments.Taking("owned", u.F.Engine);
        var chained = new Constructor("Gauge", u.Gauge, [p.Parameter!, unused], default) { DeclaringType = u.Gauge, Body = Block(), ChainKind = ConstructorChainKind.This };
        chained.ChainArgumentsList.Add(UsesFragments.Ref(p));
        var drop = new Method("Drop", u.F.Int32, [], default) { DeclaringType = u.Gauge, Body = Block() };
        var method = new Method("Tune", u.F.Int32, [], default) { DeclaringType = u.Gauge, Body = Block() };
        var rate = new Property("Rate", u.F.Int32, default) { DeclaringType = u.Gauge, Getter = new PropertyAccessor { ExpressionBody = Literal(u.F.Int32, 1L) }, Setter = new PropertyAccessor { ExpressionBody = Literal(u.F.Int32, 2L) } };
        u.V.Initializer = Literal(u.F.Int32, 3L);
        var lambda = new LambdaExpression(Node(), [], Literal(u.F.Int32, 4L), null, isStatic: false, u.Top);
        var block = new AsyncBlockExpression(Node(), Block(), u.Pending, isValueTask: false);
        var tried = MemberSignature.Nothing with { Level = ThisTier.Frozen, Reads = [new ContextRead(s.N.Conn, Holder.Borrowed)] };

        var built = SignaturePass.BodyOf(chained, null, tried);
        var getter = SignaturePass.BodyOf(rate, rate.Getter, tried);
        var stored = SignaturePass.BodyOf(u.V, null, tried);

        Assert.Equal<object>([chained.ChainArgumentsList[0], chained.Body!], built.Roots);
        Assert.Same(chained.Body, built.Body);
        Assert.Equal(Holder.Borrowed, built.This);
        Assert.Equal<ContextRead>(tried.Reads, built.Reads);
        Assert.Same(p, built.Parameters[0]);
        Assert.Same(unused, built.Parameters[1].Parameter);
        Assert.Equal(Holder.Dropping, SignaturePass.BodyOf(drop, null, tried).This);
        Assert.Equal(Holder.Frozen, SignaturePass.BodyOf(method, null, tried).This);
        Assert.Equal(new BodyResult(u.F.Int32, IsRef: false), getter.Returns);
        Assert.Same(rate.Getter!.ExpressionBody, getter.Body);
        Assert.Null(SignaturePass.BodyOf(rate, rate.Setter, tried).Returns);
        Assert.Same(u.V, stored.Initializes);
        Assert.Null(stored.Body);
        Assert.Equal(Holder.Borrowed, stored.This);
        Assert.Equal((Nesting.Function, Nesting.Task), (SignaturePass.BodyOf(lambda, null, tried).Nesting, SignaturePass.BodyOf(block, null, tried).Nesting));
    }
}