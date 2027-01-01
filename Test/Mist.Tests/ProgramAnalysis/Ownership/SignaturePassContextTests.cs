using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    [Fact]
    public void OrdinaryContextDoesNotPublishAnOwnedReadOnTheMemberOrItsCaller()
    {
        var clause = new LocalVariable("count", u.F.Int32) { IsContextBound = true, IsClauseBound = true };
        var reader = s.Static("Count", Block(Run(UsesFragments.Ref(clause))));
        reader.ContextBindingsList.Add(new ContextBinding(clause.Type, clause.Name));
        var caller = s.Static("Caller", Block(Calls(reader)));

        var signatures = s.Solve().Signatures;

        Assert.Empty(signatures.Of(reader).Reads);
        Assert.Empty(signatures.Of(caller).Reads);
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
    public void AnAbstractIndexerReadsTheSumOfWhatTheIndexersThatFillItRead()
    {
        var table = s.Typed(new AbstractType("ITable", "Probe", new Scope(null), null, null));
        var slot = s.Indexer(table, u.F.Int32, getter: null, setter: null, new Parameter("i", u.F.Int32));
        var rows = s.Typed(Class("Rows"));
        rows.BaseAbstractTypes.Add(table);
        _ = s.Indexer(rows, u.F.Int32, Block(Calls(s.Fetch)), setter: null, new Parameter("i", u.F.Int32));

        Assert.Equal(reading, s.Solve().Signatures.OfGetter(slot).Reads);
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
    public void AnInitializerAndARootNoMemberOwnsHaveASignatureUnderTheRootThatSaysWhatTheyRead()
    {
        var box = s.Owned("Box");
        var seed = s.Initialized(box, "Seed", UsesFragments.Call(s.Fetch, null));
        var entry = s.Default(box, UsesFragments.Call(s.Bump, null));

        var signatures = s.Solve().Signatures;

        Assert.Equal(reading, signatures.OfRoot(seed.Initializer!).Reads);
        Assert.Equal(changing, signatures.OfRoot(entry.Root).Reads);
        Assert.Equal(reading, SignaturePass.BodyOf(seed, null, signatures.OfRoot(seed.Initializer!)).Reads);
        Assert.Same(MemberSignature.Nothing, signatures.OfRoot(seed));
        Assert.Same(MemberSignature.Nothing, Signatures.Empty.OfRoot(entry.Root));
    }

    [Fact]
    public void AConstructionThatNamesNoConstructorReadsWhatTheTypesFieldInitializersRead()
    {
        var tray = s.Owned("Tray");
        _ = s.Initialized(tray, "Seed", UsesFragments.Call(s.Bump, null));
        var bare = s.Owned("Bare");
        var maker = s.Static("Maker", Block(Run(UsesFragments.New(tray, null, []))));
        var other = s.Static("Other", Block(Run(UsesFragments.New(bare, null, []))));

        var signatures = s.Solve().Signatures;

        Assert.Equal(changing, signatures.Of(maker).Reads);
        Assert.Empty(signatures.Of(other).Reads);
    }

    [Fact]
    public void AConstructionOfAClosedGenericTypeThatNamesNoConstructorAsksTheTypesDefinition()
    {
        _ = s.Initialized(u.F.Shelf, "Seed", UsesFragments.Call(s.Bump, null));
        var closed = u.F.Model.Interner.GetOrCreateConstructedType(u.F.Shelf, [u.F.Engine]);
        var maker = s.Static("Maker", Block(Run(UsesFragments.New(closed, null, []))));

        Assert.Equal(changing, s.Solve().Signatures.Of(maker).Reads);
    }

    [Fact]
    public void ADeclaredDropHasASignatureLikeAnyMemberAndAnOwnedParameterTheBodyNeverNamesStillEndsWhereItsMemberExits()
    {
        var latch = s.Owned("Latch");
        var drop = s.Method(latch, "Drop", u.F.Int32, Block(Calls(s.Fetch)));
        var takes = s.Static("Takes", Block(), UsesFragments.Taking("owned", latch));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.Borrowed, reading[0]), (signatures.Of(drop).Level, Assert.Single(signatures.Of(drop).Reads)));
        Assert.Equal(reading, signatures.Of(takes).Reads);
    }

    [Theory]
    [InlineData(ThisTier.Owned, true)]
    [InlineData(ThisTier.Borrowed, false)]
    public void AMemberThatOwnsItsReceiverReadsWhatTheReceiversDropReads(ThisTier tier, bool ends)
    {
        var latch = s.Typed(OwnedSlotFragments.Class("Latch", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }));
        _ = s.Method(latch, "Drop", u.F.Int32, Block(Calls(s.Fetch)));
        var close = s.Method(latch, "Close", u.F.Int32, Block());
        close.DeclaredThisTier = tier;

        Assert.Equal(ends ? reading : [], s.Solve().Signatures.Of(close).Reads);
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

    [Theory]
    [InlineData("optional")]
    [InlineData("union")]
    [InlineData("tuple")]
    [InlineData("type parameter")]
    public void ADerivedCloneReadsWhatTheCloneOfEachValueAFieldMayHoldReads(string held)
    {
        var part = s.Owned("Part");
        _ = s.Method(part, "Clone", part, Block(Calls(s.Fetch), new ReturnStatement(UsesFragments.New(part, null, []), part)));
        var clonable = s.Typed(new AbstractType("IClonable<>", "Standard", new Scope(null), null, null));
        _ = s.Method(clonable, "Clone", part, null);
        part.BaseAbstractTypes.Add(clonable);
        var box = s.Owned("Box<>");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        item.ConstraintsList.Add(new TypeConstraint(clonable));
        _ = OwnedSlotFragments.Hold(box, "Held", held switch
        {
            "optional" => new UnionType([part, u.F.Model.Type("Void")]),
            "union" => new UnionType([u.F.Engine, part]),
            "tuple" => OwnedSlotFragments.Tuple(u.F.Int32, part),
            _ => item,
        });
        box.DerivedClone = new Method("Clone", box, [], default) { DeclaringType = box, IsDerivedClone = true };

        Assert.Equal(reading, s.Solve().Signatures.Of(box.DerivedClone).Reads);
    }

    [Fact]
    public void TheClonableSlotReturnsAFreshValueAndADerivedCloneReadsWhatTheFieldsOfItsBaseClassesClone()
    {
        var clonable = s.Typed(new AbstractType("IClonable<>", "Standard", new Scope(null), null, null));
        var slot = s.Method(clonable, "Clone", u.F.Int32, null);
        var other = s.Method(clonable, "Other", u.F.Int32, null);
        var part = s.Owned("Part");
        _ = s.Method(part, "Clone", part, Block(Calls(s.Fetch), new ReturnStatement(UsesFragments.New(part, null, []), part)));
        var crate = s.Owned("Crate");
        _ = OwnedSlotFragments.Hold(crate, "Fitted", part);
        var lid = s.Owned("Lid", crate);
        lid.DerivedClone = new Method("Clone", lid, [], default) { DeclaringType = lid, IsDerivedClone = true };

        var signatures = s.Solve().Signatures;

        Assert.Equal((true, false), (signatures.Of(slot).ReturnsFresh, signatures.Of(other).ReturnsFresh));
        Assert.Equal(reading, signatures.Of(lid.DerivedClone).Reads);
    }

    [Fact]
    public void ADefaultEntrysValueIsARootOfItsOwnAndALambdaOrAnAsyncBlockItMakesStillHasItsSignature()
    {
        var timer = s.Owned("Timer");
        var lambda = new LambdaExpression(Node(), [], UsesFragments.Call(s.Fetch, null), null, isStatic: false, u.Top);
        var block = new AsyncBlockExpression(Node(), Block(Calls(s.Fetch)), u.Pending, isValueTask: false);
        var made = s.Default(timer, lambda);
        _ = s.Default(timer, block);

        var signatures = s.Solve().Signatures;
        var root = SignaturePass.BodyOf(made, null, MemberSignature.Nothing);
        var refused = Assert.Single(BodyCheck.Check(new FlowGraphs(), root, signatures, s.Clones()).Rows).Refusal;

        Assert.Equal((reading[0], reading[0]), (Assert.Single(signatures.Of(lambda).Reads), Assert.Single(signatures.Of(block).Reads)));
        Assert.Equal<object>([lambda], root.Roots);
        Assert.Equal((null, Nesting.None), (root.Body, root.Nesting));
        Assert.Equal(new RowRefusal(RowReason.Captured, lambda, s.N.Conn), refused);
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

    [Fact]
    public void WhatTheBodyCheckIsHandedForALambdaSaysWhatItsResultLeavesTheLambdaAs()
    {
        LambdaExpression lambda(IMistType returns, bool isAsync = false, bool hasBlock = false)
        {
            var type = u.F.Model.Interner.GetOrCreateFunctionType([], returns);

            return new LambdaExpression(Node(), [], hasBlock ? null : Literal(u.F.Int32, 1L), hasBlock ? Block() : null, isStatic: false, type) { IsAsync = isAsync };
        }

        BodyResult? returned(LambdaExpression made)
        {
            return SignaturePass.BodyOf(made, null, MemberSignature.Nothing).Returns;
        }

        Assert.Equal(new BodyResult(u.F.Int32, IsRef: false), returned(lambda(u.F.Int32)));
        Assert.Equal(new BodyResult(u.Pending, IsRef: false), returned(lambda(u.Pending)));
        Assert.Equal(new BodyResult(u.F.Int32, IsRef: false), returned(lambda(u.Pending, isAsync: true)));
        Assert.Null(returned(lambda(u.F.Model.Type("Void"))));
        Assert.Null(returned(lambda(u.F.Int32, hasBlock: true)));
    }

    [Fact]
    public void WhatTheBodyCheckIsHandedForAPropertyInitializerHoldsThisBorrowedAndSaysWhereTheValueIsStored()
    {
        var seeded = new Property("Seeded", u.F.Int32, default) { DeclaringType = u.Gauge, Getter = new PropertyAccessor { IsAuto = true }, Initializer = Literal(u.F.Int32, 5L) };

        var stored = SignaturePass.BodyOf(seeded, null, MemberSignature.Nothing);

        Assert.Equal<object>([seeded.Initializer!], stored.Roots);
        Assert.Same(seeded, stored.Initializes);
        Assert.Null(stored.Body);
        Assert.Equal(Holder.Borrowed, stored.This);
    }
}