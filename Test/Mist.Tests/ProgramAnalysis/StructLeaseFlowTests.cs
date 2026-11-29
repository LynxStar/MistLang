using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 7.1 for lease locals and lends of structs, over hand-built bodies: a borrowed lease of a
/// <c>linear</c> struct, inferred or declared, is its lender's location, a lease of any other struct that needs more than its
/// copy grants or whose lender changes under it is an owned clone, a lease that cannot hold a location keeps the copy's cap and
/// is refused once, and a struct lent by location aliases its holder, so it is judged against the holder's lent fields and
/// against the call's pinned operands.
/// </summary>
[Trait("Tier", "2")]
public sealed class StructLeaseFlowTests
{
    private readonly FieldLeaseFragments g = new();

    private readonly StructType ticket = Disciplined(Declared("Ticket"));

    private readonly StructType pair = Declared("Pair");

    private readonly Field t;

    private readonly Field p;

    private readonly Method punch;

    private readonly Method widen;

    public StructLeaseFlowTests()
    {
        _ = Hold(ticket, "N", g.F.Int32);
        _ = Hold(pair, "A", g.F.Engine);
        t = Hold(g.Car, "T", ticket);
        p = Hold(g.Car, "P", pair);
        punch = g.F.Method(ticket, "Punch", ThisTier.Borrowed);
        widen = g.F.Method(pair, "Widen", ThisTier.Borrowed);
        g.F.Model.Model.Clones = new CloneDerivation([.. g.F.Types, g.Car, ticket, pair]);
    }

    [Fact]
    public void ABorrowedLeaseOfALinearStructFieldIsTheFieldsLocation()
    {
        var s = Local("s", ticket, infers: true);
        var member = g.F.Body(g.Car, "M", null, Declare(s, Access(This(g.Car), t)), Run(CallOn(Ref(s), punch)));
        using var entered = g.Entered();

        var locals = LocalOwnership.For(member.Body!);
        Assert.Equal(ThisTier.Borrowed, locals.Of(s));
        Assert.Equal(StructLease.Location, StructLeases.Of(s, locals));
        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(member));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Fact]
    public void ALeaseOfAnOwnedStructThatChangesItIsAClone()
    {
        var s = Local("s", pair, infers: true);
        var clone = Into(s, Access(This(g.Car), p));
        var member = g.F.Body(g.Car, "M", null, Declare(s, clone), Run(CallOn(Ref(s), widen)));
        using var entered = g.Entered();

        var locals = LocalOwnership.For(member.Body!);
        Assert.Equal(ThisTier.Owned, locals.Of(s));
        Assert.True(locals.Applies(clone));
        Assert.Null(StructLeases.Of(s, locals));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Fact]
    public void ADeclaredBorrowedLeaseOfALinearStructFieldIsTheFieldsLocation()
    {
        var s = Local("s", ticket, OwnershipKind.Borrowed);
        var declaration = Declare(s, Access(This(g.Car), t));
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, declaration, Run(CallOn(Ref(s), punch)));
        using var entered = g.Entered();

        Assert.Equal(StructLease.Location, StructLeases.Of(declaration, LocalOwnership.For(member.Body!)));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Fact]
    public void ADeclaredBorrowedLeaseOfALinearStructGivenItsValueLaterIsJudgedAsTheLocationItDeclares()
    {
        var s = Local("s", ticket, OwnershipKind.Borrowed);
        var declaration = Declare(s, null);
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, declaration, Run(Assign(Ref(s), Access(This(g.Car), t))), Run(CallOn(Ref(s), punch)));
        using var entered = g.Entered();

        Assert.Equal(StructLease.Location, StructLeases.Of(declaration, LocalOwnership.For(member.Body!)));
    }

    [Fact]
    public void ALeaseOfAnOwnedStructFieldOfAnOwnedLocalThatChangesItIsAClone()
    {
        var d = Local("d", g.Car, OwnershipKind.Owned);
        var s = Local("s", pair, infers: true);
        var clone = Into(s, Access(Ref(d), p));
        var body = HandBuiltModel.Block(Declare(d, New(g.Car)), Declare(s, clone), Run(CallOn(Ref(s), widen)), Run(Pass(g.Look, Access(Ref(d), g.Spare))));
        using var entered = g.Entered();

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Owned, locals.Of(s));
        Assert.True(locals.Applies(clone));
        Assert.Empty(g.Diagnose(body, null));
    }

    [Fact]
    public void ALeaseOfAnOwnedStructWhoseLenderChangesUnderItIsAClone()
    {
        var s = Local("s", pair, infers: true);
        var clone = Into(s, Access(This(g.Car), p));
        var look = Static("Peek", g.F.Void, Tiered("m", pair, OwnershipKind.Frozen));
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, Declare(s, clone), Run(CallOn(Access(This(g.Car), p), widen)), Run(Pass(look, Ref(s))));
        using var entered = g.Entered();

        var locals = LocalOwnership.For(member.Body!);
        Assert.Equal(ThisTier.Owned, locals.Of(s));
        Assert.True(locals.Applies(clone));
        Assert.Null(StructLeases.Of(s, locals));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Fact]
    public void AReadOfALinearStructWhoseLenderChangesUnderItReadsTheLendersLocation()
    {
        var s = Local("s", ticket, infers: true);
        var peek = Static("Peek", g.F.Void, Tiered("t", ticket, OwnershipKind.Unrestricted, isRef: true, isReadonly: true));
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, Declare(s, Access(This(g.Car), t)), Run(CallOn(Access(This(g.Car), t), punch)), Run(Pass(peek, Ref(s))));
        using var entered = g.Entered();

        Assert.Equal(StructLease.ReadonlyLocation, StructLeases.Of(s, LocalOwnership.For(member.Body!)));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Fact]
    public void ALeaseOfAnOwnedStructThatOnlyReadsItStaysACopy()
    {
        var s = Local("s", pair, infers: true);
        var clone = Into(s, Access(This(g.Car), p));
        var look = Static("Peek", g.F.Void, Tiered("m", pair, OwnershipKind.Frozen));
        var member = g.F.Body(g.Car, "M", null, Declare(s, clone), Run(Pass(look, Ref(s))));
        using var entered = g.Entered();

        var locals = LocalOwnership.For(member.Body!);
        Assert.False(locals.Applies(clone));
        Assert.Equal(StructLease.Copy, StructLeases.Of(s, locals));
    }

    [Fact]
    public void ALinearStructLeaseInAFrozenMemberIsRefusedOnceAtTheUse()
    {
        var s = Local("s", ticket, infers: true);
        var member = new Method("M", g.F.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = g.Car,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(Declare(s, Access(This(g.Car), t)), Run(CallOn(Ref(s), punch, 37))),
            DeclarationNode = HandBuiltModel.Node(12),
        };
        g.Car.MethodsList.Add(member);
        using var entered = g.Entered();

        var found = Assert.Single(g.Diagnose(member.Body!, member));
        Assert.Equal("MIST0569", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void ALinearStructLeaseGivenItsValueByAssignmentIsRefusedAndJudgedAtItsRequiredTier()
    {
        var s = Local("s", ticket, infers: true);
        var member = g.F.Body(g.Car, "M", null, Declare(s, null), Run(Assign(Ref(s), Access(This(g.Car), t))), Run(CallOn(Ref(s), punch)));
        using var entered = g.Entered();

        Assert.Equal(StructLease.Location, StructLeases.Of(s, LocalOwnership.For(member.Body!)));
        Assert.Equal("MIST0569", Assert.Single(g.Diagnose(member.Body!, member)).Number.Value);
    }

    [Fact]
    public void AStructLentByLocationWhileItsFieldIsLeasedIsRefusedOnce()
    {
        var rig = Disciplined(Declared("Rig"));
        var engine = Hold(rig, "E", g.F.Engine);
        g.F.Model.Model.Clones = new CloneDerivation([.. g.F.Types, g.Car, ticket, pair, rig]);
        var lend = Static("Lend", g.F.Void, Tiered("r", rig, OwnershipKind.Borrowed));
        var r = Local("r", rig, infers: true);
        var e = Local("e", g.F.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(r, New(rig)), Declare(e, Into(e, Access(Ref(r), engine))), Run(Pass(lend, Ref(r, 37))), Run(Pass(g.Look, Ref(e))));

        var found = Assert.Single(g.Diagnose(body, null));
        Assert.Equal("MIST0234", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void AStructLentByLocationAfterACopyOfItIsPinnedIsRefusedOnce()
    {
        var count = Static("Count", g.F.Int32, Tiered("t", ticket, OwnershipKind.Borrowed));
        var read = Static("Read", g.F.Void, Tiered("t", ticket, OwnershipKind.Frozen), Tiered("n", g.F.Int32, OwnershipKind.Unrestricted));
        var held = Local("t", ticket, OwnershipKind.Owned);
        var lent = Pass(count, Ref(held));
        var body = HandBuiltModel.Block(Declare(held, New(ticket)), Run(Pass(read, Ref(held), lent)));

        Assert.True(Assert.Single(CallOperands.Of(lent, new ThisTiers())).ByLocation);
        Assert.Equal("MIST0579", Assert.Single(g.Diagnose(body, null)).Number.Value);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "MIST0230")]
    public void AStructFrozenForItsHolderIsLentToABorrowOnlyAsAClone(bool cloned, string? expected)
    {
        var q = Bound(Tiered("q", pair, OwnershipKind.Frozen));
        var tune = Static("Tune", g.F.Void, Tiered("m", pair, OwnershipKind.Borrowed));
        Expression lent = cloned ? new CloneExpression(HandBuiltModel.Node(), Ref(q), copiesOwnedFields: true) : Ref(q);
        var body = HandBuiltModel.Block(Run(Pass(tune, lent)));
        using var entered = g.Entered();

        Assert.Equal(expected, g.Diagnose(body, null).SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("an async member")]
    [InlineData("an async local function")]
    public void ALinearStructLeaseHeldByLocationInAsyncCodeIsReportedOnceAtItsDeclaration(string holder)
    {
        var s = new LocalVariable("s", ticket) { InfersOwnership = true, DeclarationNode = HandBuiltModel.Node(37) };
        var lease = HandBuiltModel.Block(Declare(s, Access(This(g.Car), t)), Run(CallOn(Ref(s), punch)));
        var asynchronous = DeclarationFragments.Public with { IsAsync = true };
        var work = new Method("Work", g.F.Void, [], asynchronous) { Body = lease };
        var member = new Method("M", g.F.Void, [], holder == "an async member" ? asynchronous : DeclarationFragments.Public)
        {
            DeclaringType = g.Car,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = holder == "an async member" ? lease : HandBuiltModel.Block(new LocalFunctionStatement(work, [])),
            DeclarationNode = HandBuiltModel.Node(12),
        };
        g.Car.MethodsList.Add(member);
        using var entered = g.Entered();

        var found = Assert.Single(g.F.Model.Analyze(new SlotBorrowAnalyzer(), member.Body!, member: member));
        Assert.Equal("MIST0581", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void ADeclaredLinearStructLeaseTheBackendCannotLocateIsReportedAtItsDeclarationAndAtItsAssignment()
    {
        var s = new LocalVariable("s", ticket) { Ownership = OwnershipKind.Borrowed, DeclarationNode = HandBuiltModel.Node(37) };
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, Declare(s, null), Run(Assign(Ref(s), Access(This(g.Car), t))));
        using var entered = g.Entered();

        var found = g.F.Model.Analyze(new SlotBorrowAnalyzer(), member.Body!, member: member);
        Assert.Equal(["MIST0582", "MIST0582"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains(found, diagnostic => Assert.IsType<SourceRange>(diagnostic.Location).Offset == 37);
    }

    [Fact]
    public void APatternVariableTestingALinearStructLocalIsNotLentByLocation()
    {
        var held = Local("t", ticket, OwnershipKind.Owned);
        var k = Local("k", ticket);
        var stamp = Static("Stamp", g.F.Void, Tiered("t", ticket, OwnershipKind.Borrowed));
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(held), new TypeTestPattern(HandBuiltModel.Node(), ticket, k), g.F.Int32);
        var body = HandBuiltModel.Block(Declare(held, New(ticket)), Run(test), Run(Pass(stamp, Ref(k, 37))));

        var found = Assert.Single(g.F.Model.Analyze(new SlotBorrowAnalyzer(), body));
        Assert.Equal("MIST0582", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    private static StructType Declared(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
    }

    private static StructType Disciplined(StructType type)
    {
        type.Modifiers = type.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        return type;
    }
}