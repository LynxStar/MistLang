using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class ReceiverCaptureTests
{
    private readonly StatementUsesFragments body = new();
    private readonly LocalVariable page;
    private readonly LocalVariable list;
    private readonly Method add;
    private readonly ConstructedType array;

    public ReceiverCaptureTests()
    {
        var u = body.U;
        page = u.Local("page", u.F.Ticket);
        list = u.Local("list", u.F.Rig);
        var value = Taking("borrowed", page.Type);
        value.RetainedOwnership = OwnershipKind.Borrowed;
        add = u.Method(u.F.Rig, "Add", u.F.Void, ThisTier.Borrowed, default, value);
        u.F.Rig.MethodsList.Add(add);
        var loan = u.F.Model.Interner.GetOrCreateQualifiedType(page.Type, OwnershipKind.Borrowed);
        var element = u.F.Model.Interner.GetOrCreateUnionType([loan, u.F.Void]);
        array = new ConstructedType(u.F.Model.Type("Array<,>"), [element, new LiftedType(u.F.Int32, 2)]);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    public void ACallConsumesTheGuardForItsDeclaredReceiverSlot(bool guard, bool repeat, int refusals)
    {
        var u = body.U;
        var field = Backing(true);
        var store = u.Method(u.F.Rig, "Store", u.F.Void, ThisTier.Borrowed, default, new Parameter("index", u.F.Int32));
        store.EmptyStorageConditions.Add(new EmptyStorageCondition(field, 0));
        var index = Literal(u.F.Int32, 0);
        var location = new IndexExpression(Node(), new FieldReferenceExpression(Node(), field), index, array.TypeArguments[0]);
        var absent = new IsPatternExpression(Node(), location, new TypeTestPattern(Node(), u.F.Void, null) { TestsAbsence = true }, u.F.Model.Type("Boolean"));
        ExpressionStatement invoke()
        {
            return Run(Call(store, new ThisExpression(Node(), u.F.Rig), index));
        }

        var calls = repeat ? Block(invoke(), invoke()) : Block(invoke());
        var result = body.Walk(guard ? Block(new IfStatement(absent, calls, null)) : calls);
        Assert.Equal(refusals, result.Rows.Count);
        Assert.All(result.Rows, row => Assert.Equal(RowReason.RetainedArrayLease, row.Reason));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheOwnerResumesOnlyAfterTheReceiverDrops(bool explicitDrop)
    {
        var early = OwnedSlotFragments.Access(Ref(page), body.U.F.Id);
        var resumed = OwnedSlotFragments.Access(Ref(page), body.U.F.Id);
        var keep = Run(Call(add, Ref(list), Ref(page)));
        var drop = body.U.Method(body.U.F.Rig, "Drop", body.U.F.Void, ThisTier.Owned);
        var after = explicitDrop
            ? Block(Declare(list), keep, Run(early), Run(Call(drop, Ref(list))), Run(resumed))
            : Block(Block(Declare(list), keep, Run(early)), Run(resumed));
        var result = body.Walk(Block(Declare(page), after));

        Assert.Empty(result.Rows);
        var refusal = Assert.Single(result.Uses);
        Assert.Same(early, refusal.Use.At);
        Assert.Equal(new Place(page), refusal.Lent?.Lender);
        Assert.Empty(result.Exit.Grants);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOwningCaptureMustRespectTheInnerLendersLifetime(bool escapes)
    {
        var u = body.U;
        var outer = u.Local("outer", u.F.Rig);
        var inner = Taking("owned", list.Type);
        inner.RetainedOwnership = OwnershipKind.Owned;
        var store = u.Method(u.F.Rig, "Store", u.F.Void, ThisTier.Borrowed, default, inner);
        var keep = Run(Call(add, Ref(list), Ref(page)));
        var move = Run(Call(store, Ref(outer), Ref(list)));
        var early = OwnedSlotFragments.Access(Ref(page), u.F.Id);
        var result = body.Walk(escapes
            ? Block(Declare(outer), Block(Declare(page), Declare(list), keep, move))
            : Block(Declare(page), Block(Declare(outer), Block(Declare(list), keep, move), Run(early)), Run(OwnedSlotFragments.Access(Ref(page), u.F.Id))));

        if(escapes)
        {
            Assert.Equal(RowReason.RetainedArrayLease, Assert.Single(result.Rows).Reason);
        }
        else
        {
            Assert.Empty(result.Rows);
            Assert.Same(early, Assert.Single(result.Uses).Use.At);
        }
    }

    [Theory]
    [InlineData("frozen")]
    [InlineData("borrowed")]
    public void TheOwnerCanReadButCannotWriteUntilTheLastFrozenHolderEnds(string inputTier)
    {
        var u = body.U;
        var value = Taking(inputTier, page.Type);
        value.RetainedOwnership = OwnershipKind.Frozen;
        var freeze = u.Method(u.F.Rig, "Freeze", u.F.Void, ThisTier.Borrowed, default, value);
        var other = u.Local("other", list.Type);

        AssignmentExpression write()
        {
            return StoreFragments.Assign(OwnedSlotFragments.Access(Ref(page), u.F.Id), Literal(u.F.Int32, 7));
        }

        var early = write();
        var earlyMove = Ref(page);
        var result = body.Walk(Block(Declare(page), Block(Declare(list),
            Run(Call(freeze, Ref(list), Ref(page))),
            Block(Declare(other), Run(Call(freeze, Ref(other), Ref(page)))),
            Run(OwnedSlotFragments.Access(Ref(page), u.F.Id)), Run(early), Run(Call(body.Sink(type: page.Type), null, earlyMove))),
            Run(write())));

        Assert.Empty(result.Rows);
        Assert.Equal(inputTier == "frozen" ? 2 : 3, result.Uses.Count);
        Assert.All(result.Uses, refusal => Assert.Equal(Holder.Frozen, refusal.Lent?.Tier));
        Assert.Contains(result.Uses, refusal => refusal.Use.Action == UseAction.Write && ReferenceEquals(early.Target, refusal.Use.At));
        Assert.Contains(result.Uses, refusal => ReferenceEquals(refusal.Use.At, earlyMove));
        Assert.Empty(result.Exit.Grants);
    }

    [Theory]
    [InlineData("readonly ref")]
    [InlineData("frozen")]
    [InlineData("borrowed")]
    public void ARetainedLiveViewPermitsOwnerWritesButDelaysTheMoveUntilRelease(string inputTier)
    {
        var u = body.U;
        var value = Taking(inputTier, page.Type);
        value.RetainedOwnership = OwnershipKind.ReadonlyRef;
        var keep = u.Method(u.F.Rig, "Keep", u.F.Void, ThisTier.Borrowed, default, value);
        var consume = body.Sink(type: page.Type);
        var early = Ref(page);
        var write = StoreFragments.Assign(OwnedSlotFragments.Access(Ref(page), u.F.Id), Literal(u.F.Int32, 15));
        var result = body.Walk(Block(Declare(page),
            Block(Declare(list), Run(Call(keep, Ref(list), Ref(page))), Run(write), Run(Call(consume, null, early))),
            Run(Call(consume, null, Ref(page)))));

        Assert.Empty(result.Rows);
        var refusal = Assert.Single(result.Uses);
        Assert.Same(early, refusal.Use.At);
        Assert.Equal(Holder.ReadonlyRef, refusal.Lent?.Tier);
        Assert.Empty(result.Exit.Grants);
    }

    [Fact]
    public void ACaptureCannotOutliveALocalLender()
    {
        var source = Ref(page);
        var result = body.Walk(Block(Declare(list), Block(Declare(page), Run(Call(add, Ref(list), source)))));
        var row = Assert.Single(result.Rows);
        Assert.Equal(RowReason.RetainedArrayLease, row.Reason);
        Assert.Same(source, row.At);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void StoringAParameterInTheReceiverRequiresItsCaptureAndStableBacking(bool captured, bool stable, bool allowed)
    {
        var u = body.U;
        var parameter = Taking("borrowed", page.Type);
        parameter.RetainedOwnership = captured ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted;
        var value = new LocalVariable("value", page.Type) { Parameter = parameter };
        var field = Backing(stable);

        IndexExpression slot()
        {
            return new IndexExpression(Node(), OwnedSlotFragments.Access(new ThisExpression(Node(), u.F.Rig), field), Literal(u.F.Int32, 0), array.TypeArguments[0]);
        }

        var absent = new IsPatternExpression(Node(), slot(), new TypeTestPattern(Node(), u.F.Void, null) { TestsAbsence = true }, u.F.Model.Type("Boolean"));
        var store = Run(StoreFragments.Assign(slot(), Ref(value)));
        var again = OwnedSlotFragments.Access(Ref(value), u.F.Id);
        var result = body.Walk(Block(new IfStatement(absent, Block(store, Run(again)), null)), value);
        if(allowed)
        {
            Assert.Empty(result.Rows);
            Assert.Contains(result.Uses, refusal => ReferenceEquals(refusal.Use.At, again));
        }
        else
        {
            Assert.Equal(RowReason.RetainedArrayLease, Assert.Single(result.Rows).Reason);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void SwappingRetainedElementsRequiresTheSameStableHolder(bool stable, bool otherField)
    {
        var u = body.U;
        var first = Backing(stable);
        var second = otherField ? Backing(stable) : first;
        var implicitField = new FieldReferenceExpression(Node(), first);
        var explicitField = OwnedSlotFragments.Access(new ThisExpression(Node(), u.F.Rig), second);
        var left = new IndexExpression(Node(), implicitField, Literal(u.F.Int32, 0), array.TypeArguments[0]);
        var right = new IndexExpression(Node(), explicitField, Literal(u.F.Int32, 1), array.TypeArguments[0]);
        var swap = new SwapExpression(Node(), left, right, u.F.Void);
        var result = body.Walk(Block(Run(swap)));

        if(stable)
        {
            Assert.Empty(result.Rows);
            Assert.Empty(result.Uses);
        }
        else
        {
            var refused = Assert.Single(result.Rows);
            Assert.Equal(RowReason.RetainedArrayLease, refused.Reason);
            Assert.Same(swap, refused.At);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DropCannotPassTheBackingOrTheReceiverToANewOwner(bool whole)
    {
        var u = body.U;
        var field = Backing(stable: true);
        var self = new ThisExpression(Node(), u.F.Rig);
        Expression escaping = whole ? self : OwnedSlotFragments.Access(self, field);
        var block = Block(Run(Call(body.Sink(type: escaping.Type), null, escaping)));
        var drop = u.Method(u.F.Rig, "Drop", u.F.Void, ThisTier.Owned);
        var view = body.View(block);
        var result = BodyCheck.Check(new FlowGraphs(), new CheckedBody(drop, [block], Holder.Dropping) { Body = block }, view.Signatures, view.Clones);
        var row = Assert.Single(result.Rows).Refusal;
        Assert.Equal(RowReason.RetainedArrayLease, row.Reason);
        Assert.Same(escaping, row.At);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void TheSameParameterMustBackTheForwardedLoanOrTheReturnedList(bool whole, bool correct)
    {
        var u = body.U;
        var first = u.Written("first", page.Type, "borrowed");
        var second = u.Written("second", page.Type, "borrowed");
        var alias = u.Local("alias", page.Type, Holder.Borrowed);
        var old = u.Local("old", page.Type, Holder.Borrowed);
        var bind = Declare(alias, Ref(correct ? first : second));
        var again = Declare(old, Ref(alias));
        var returned = Ref(whole ? old : list);
        var result = new ReturnStatement(returned, returned.Type);
        var block = whole ? Block(bind, again, result)
            : Block(bind, again, Declare(list), Run(Call(add, Ref(list), Ref(old))), result);
        var view = body.View(block, first, second) with { ReturnedLoan = first, ReturnsWholeLoan = whole };
        var walked = WalkWith(block, view);

        Assert.Empty(walked.Uses);
        if(correct)
        {
            Assert.Empty(walked.Rows);
        }
        else
        {
            var refusal = Assert.Single(walked.Rows);
            Assert.Equal(RowReason.RetainedArrayLease, refusal.Reason);
            Assert.Same(returned, refusal.At);
        }
    }

    [Fact]
    public void AProvenLoanCannotExcuseAnAdditionalLenderInTheResult()
    {
        var u = body.U;
        var first = u.Written("first", page.Type, "borrowed");
        var second = u.Written("second", page.Type, "borrowed");
        var alias = u.Local("alias", page.Type, Holder.Borrowed);
        var returned = Ref(list);
        var block = Block(Declare(alias, Ref(second)), Declare(list), Run(Call(add, Ref(list), Ref(first))),
            Run(Call(add, Ref(list), Ref(alias))), new ReturnStatement(returned, list.Type));
        var walked = WalkWith(block, body.View(block, first, second) with { ReturnedLoan = first });

        Assert.Empty(walked.Uses);
        var refusal = Assert.Single(walked.Rows);
        Assert.Equal(RowReason.RetainedArrayLease, refusal.Reason);
        Assert.Same(returned, refusal.At);
    }

    [Fact]
    public void AnOutstandingReborrowStillSuspendsTheDeclaredInput()
    {
        var u = body.U;
        var first = u.Written("first", page.Type, "borrowed");
        var alias = u.Local("alias", page.Type, Holder.Borrowed);
        var returned = Ref(first);
        var block = Block(Declare(alias, Ref(first)), new ReturnStatement(returned, page.Type));
        var walked = WalkWith(block, body.View(block, first) with { ReturnedLoan = first, ReturnsWholeLoan = true });

        Assert.Empty(walked.Rows);
        var refusal = Assert.Single(walked.Uses);
        Assert.Same(returned, refusal.Use.At);
        Assert.Equal(new Place(first), refusal.Lent?.Lender);
    }

    private Field Backing(bool stable)
    {
        var holder = body.U.F.Rig;
        var field = new Field("backing", array, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = stable }) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }
}