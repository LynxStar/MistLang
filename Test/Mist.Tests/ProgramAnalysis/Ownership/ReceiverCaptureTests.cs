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
        value.IsRetainedByReceiver = true;
        add = u.Method(u.F.Rig, "Add", u.F.Void, ThisTier.Borrowed, default, value);
        u.F.Rig.MethodsList.Add(add);
        var loan = u.F.Model.Interner.GetOrCreateQualifiedType(page.Type, OwnershipKind.Borrowed);
        var element = u.F.Model.Interner.GetOrCreateUnionType([loan, u.F.Void]);
        array = new ConstructedType(u.F.Model.Type("Array<,>"), [element, new LiftedType(u.F.Int32, 2)]);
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
        parameter.IsRetainedByReceiver = captured;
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
        var result = BodyCheck.Check(new CheckedBody(drop, [block], Holder.Dropping) { Body = block }, view.Signatures, view.Clones);
        var row = Assert.Single(result.Rows).Refusal;
        Assert.Equal(RowReason.RetainedArrayLease, row.Reason);
        Assert.Same(escaping, row.At);
    }

    private Field Backing(bool stable)
    {
        var holder = body.U.F.Rig;
        var field = new Field("backing", array, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = stable }) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }
}