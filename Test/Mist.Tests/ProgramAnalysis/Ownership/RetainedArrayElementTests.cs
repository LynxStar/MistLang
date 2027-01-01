using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class RetainedArrayElementTests
{
    private readonly StatementUsesFragments body = new();
    private readonly LocalVariable owner;
    private readonly LocalVariable pages;
    private readonly IMistType element;
    private readonly IMistType array;

    public RetainedArrayElementTests()
    {
        var u = body.U;
        owner = u.Local("page", u.F.Ticket);
        var borrowed = u.F.Model.Interner.GetOrCreateQualifiedType(owner.Type, OwnershipKind.Borrowed);
        element = u.F.Model.Interner.GetOrCreateUnionType([borrowed, u.F.Void]);
        array = new ConstructedType(u.F.Model.Type("Array<,>"), [element, new LiftedType(u.F.Int32, 2)]);
        pages = u.Local("pages", array);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void FillingATrackedOptionalSlotRequiresAbsenceAndOnlyMovesAnOwnedInput(bool guarded, bool owned)
    {
        var u = body.U;
        if(!owned)
        {
            u.F.Ticket.Modifiers = u.F.Ticket.Modifiers with { Discipline = SubstructuralDiscipline.Relevant, IsOwned = false };
        }

        var optional = u.F.Model.Interner.GetOrCreateUnionType([owner.Type, u.F.Void]);
        var storage = u.Local("storage", new ConstructedType(u.F.Model.Type("Array<,>"), [optional, new LiftedType(u.F.Int32, 2)]));
        IndexExpression slot()
        {
            return new IndexExpression(Node(), Ref(storage), Literal(u.F.Int32, 0), optional);
        }

        var destination = slot();
        var store = Run(StoreFragments.Assign(destination, Ref(owner)));
        var absent = new IsPatternExpression(Node(), slot(), new TypeTestPattern(Node(), u.F.Void, null) { TestsAbsence = true }, u.F.Model.Type("Boolean"));
        var after = ReadPage();
        var branches = guarded ? new IfStatement(absent, Block(store), null) : (Statement)store;
        var result = body.Walk(Block(Declare(owner), Declare(storage), branches, Run(after)));
        if(guarded)
        {
            Assert.Empty(result.Rows);
            if(owned)
            {
                Assert.Equal(new Place(owner), Assert.Single(result.Uses).Moved);
            }
            else
            {
                Assert.Empty(result.Uses);
            }
        }
        else
        {
            Assert.Same(destination, Assert.Single(result.Rows).At);
        }
    }

    [Fact]
    public void TheArrayHoldsAnExclusiveGrantAcrossTheJoinAndReleasesItAtItsEnd()
    {
        var before = ReadPage();
        var after = ReadPage();
        var result = body.Walk(Block(Declare(owner), Block(Declare(pages), Guard(0, Store(0)), Run(before)), Run(after)));

        Assert.Empty(result.Rows);
        var refusal = Assert.Single(result.Uses);
        Assert.Same(before, refusal.Use.At);
        Assert.Equal(new Place(owner), refusal.Lent?.Lender);
        Assert.Equal(Holder.Borrowed, refusal.Lent?.Tier);
        Assert.Empty(result.Exit.Grants);
    }

    [Fact]
    public void AStoreRequiresAnUninvalidatedProofForItsOwnSlotOnEveryPath()
    {
        var anotherIndex = Guard(0, Store(1));
        var joined = Guard(0);
        var call = Run(Call(body.U.Static("Change", body.U.F.Void), null));
        var stale = Guard(0, call, Store(0));

        foreach(var statements in new Statement[][] { [anotherIndex], [joined, Store(0)], [stale] })
        {
            var result = body.Walk(Block([Declare(owner), Declare(pages), .. statements]));
            Assert.Equal(RowReason.RetainedArrayLease, Assert.Single(result.Rows).Reason);
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AGuardDependsOnTheSameUnchangedIndex(bool another, bool rebind, bool allowed)
    {
        var u = body.U;
        var i = u.Local("i", u.F.Int32);
        var j = u.Local("j", u.F.Int32);
        var slot = new IndexExpression(Node(), Ref(pages), Ref(i), element);
        var absent = new TypeTestPattern(Node(), u.F.Void, null) { TestsAbsence = true };
        var condition = new IsPatternExpression(Node(), slot, absent, u.F.Model.Type("Boolean"));
        var target = new IndexExpression(Node(), Ref(pages), Ref(another ? j : i), element);
        var store = Run(StoreFragments.Assign(target, Ref(owner)));
        var then = rebind ? Block(Run(StoreFragments.Assign(Ref(i), Literal(i.Type, 1))), store) : Block(store);
        var result = body.Walk(Block(Declare(owner), Declare(pages), Declare(i, Literal(i.Type, 0)),
            Declare(j, Literal(j.Type, 0)), new IfStatement(condition, then, null)));

        Assert.Empty(result.Uses);
        if(allowed)
        {
            Assert.Empty(result.Rows);
        }
        else
        {
            Assert.Same(target, Assert.Single(result.Rows).At);
        }
    }

    [Fact]
    public void AnArrayCannotRetainALenderWhoseScopeEndsFirst()
    {
        var result = body.Walk(Block(Declare(pages), Block(Declare(owner), Guard(0, Store(0)))));
        Assert.Equal(RowReason.RetainedArrayLease, Assert.Single(result.Rows).Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheKnownUntrackedAlternativePermitsOrdinaryOverwrite(bool guarded)
    {
        var u = body.U;
        var elementType = u.F.Model.Interner.GetOrCreateUnionType([owner.Type, u.F.Int32]);
        var storage = u.Local("storage", new ConstructedType(u.F.Model.Type("Array<,>"), [elementType, new LiftedType(u.F.Int32, 1)]));
        IndexExpression slot()
        {
            return new IndexExpression(Node(), Ref(storage), Literal(u.F.Int32, 0), elementType);
        }

        var store = Run(StoreFragments.Assign(slot(), Ref(owner)));
        var matches = new IsPatternExpression(Node(), slot(), new TypeTestPattern(Node(), u.F.Int32, null, u.F.Int32), u.F.Model.Type("Boolean"));
        var result = body.Walk(Block(Declare(owner), Declare(storage), guarded ? new IfStatement(matches, Block(store), null) : store));

        Assert.Equal(guarded, result.Rows.Count == 0);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void OnlyAnAbsentLiteralNeedsNoLocalToTrackItsLeases(OwnershipKind mode)
    {
        var u = body.U;
        var optional = new UnionType([QualifiedType.Create(owner.Type, mode), u.F.Void]);
        var storage = new ConstructedType(u.F.Model.Type("Array<,>"), [optional, new LiftedType(u.F.Int32, 2)]);
        var vacant = new VoidLiteralExpression(Node(), VoidReading.Absence, optional);
        var empty = new ArrayLiteralExpression(Node(), optional, [vacant, vacant], storage);
        var present = new ArrayLiteralExpression(Node(), optional, [vacant, Ref(owner)], storage);
        var result = body.Walk(Block(Declare(owner), Run(empty), Run(present)));

        Assert.Same(present, Assert.Single(result.Rows).At);
        Assert.Empty(result.Exit.Grants);
    }

    [Fact]
    public void ALocalMoveCarriesTheLeaseToItsNewHolder()
    {
        var other = body.U.Local("other", array);
        var literal = new ArrayLiteralExpression(Node(), element, [Ref(owner)], array);
        var before = ReadPage();
        var result = body.Walk(Block(Declare(owner), Declare(pages, literal),
            Block(Declare(other, Ref(pages)), Run(before)), Run(ReadPage())));

        Assert.Empty(result.Rows);
        Assert.Same(before, Assert.Single(result.Uses).Use.At);
        Assert.Empty(result.Exit.Grants);
    }

    [Fact]
    public void AnExchangeMayReorderRetainedSlotsOnlyWithinOneHolder()
    {
        var other = body.U.Local("other", array);
        var within = new SwapExpression(Node(), Slot(0), Slot(1), body.U.F.Void);
        var between = new SwapExpression(Node(), Slot(0), Slot(0, other), body.U.F.Void);
        var extract = StoreFragments.Take(Slot(0));
        var result = body.Walk(Block(Declare(pages), Declare(other), Run(within), Run(between), Run(extract)));

        Assert.Equal([between, extract], result.Rows.Select(refusal => refusal.At));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericTestCannotTurnABorrowedArrayClosingIntoAnOwningArray(bool forwarded)
    {
        var u = body.U;
        var probe = u.Static("Inspect", u.F.Void);
        var parameter = new TypeParameter("T", 0, u.Gauge.Scope, u.Gauge);
        probe.TypeParametersList.Add(parameter);
        var owning = new ConstructedType(u.F.Model.Type("Array<,>"), [u.F.Ticket, new LiftedType(u.F.Int32, 2)]);
        var test = new IsPatternExpression(Node(), Ref(u.Local("input", parameter)),
            new TypeTestPattern(Node(), owning, null), u.F.Model.Type("Boolean"));
        var registry = u.F.Model.Model.ConstructorConstraintClosures;
        if(forwarded)
        {
            var caller = u.Static("Forward", u.F.Void);
            var through = new TypeParameter("U", 0, u.Gauge.Scope, u.Gauge);
            caller.TypeParametersList.Add(through);
            registry.RecordMethod(probe, [through], TypeSubstitution.Empty, Node());
            registry.RecordMethod(caller, [array], TypeSubstitution.Empty, Node());
        }
        else
        {
            registry.RecordMethod(probe, [array], TypeSubstitution.Empty, Node());
        }

        var finding = Assert.Single(u.F.Model.Analyze(new PatternAnalyzer(), test, owner: u.Gauge, member: probe));
        Assert.Equal(ProgramAnalysisDiagnostics.UntestableElementQualification.Number, finding.Number);
    }

    private MemberAccessExpression ReadPage()
    {
        return OwnedSlotFragments.Access(Ref(owner), body.U.F.Id);
    }

    private IndexExpression Slot(int index, LocalVariable? holder = null)
    {
        return new IndexExpression(Node(), Ref(holder ?? pages), Literal(body.U.F.Int32, index), element);
    }

    private ExpressionStatement Store(int index)
    {
        return Run(StoreFragments.Assign(Slot(index), Ref(owner)));
    }

    private IfStatement Guard(int index, params Statement[] statements)
    {
        var absent = new TypeTestPattern(Node(), body.U.F.Void, null) { TestsAbsence = true };
        var condition = new IsPatternExpression(Node(), Slot(index), absent, body.U.F.Model.Type("Boolean"));
        return new IfStatement(condition, Block(statements), null);
    }
}