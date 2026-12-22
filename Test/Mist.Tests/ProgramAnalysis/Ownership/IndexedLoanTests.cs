using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class IndexedLoanTests
{
    private readonly StatementUsesFragments body = new();
    private readonly LocalVariable first;
    private readonly LocalVariable second;
    private readonly LocalVariable next;
    private readonly LocalVariable old;
    private readonly LocalVariable array;
    private readonly ConstructedType storage;

    public IndexedLoanTests()
    {
        var u = body.U;
        first = u.Written("first", u.F.Ticket, "borrowed");
        second = u.Written("second", first.Type, "borrowed");
        next = u.Written("next", first.Type, "borrowed");
        old = u.Local("old", first.Type, Holder.Borrowed);
        var element = u.F.Model.Interner.GetOrCreateQualifiedType(first.Type, OwnershipKind.Borrowed);
        storage = new ConstructedType(u.F.Model.Type("Array<,>"), [element, new LiftedType(u.F.Int32, 2)]);
        array = u.Local("array", storage);
    }

    [Theory]
    [InlineData("frozen", true)]
    [InlineData("borrowed", false)]
    public void TheParameterTierDeterminesWhetherTheStoredLenderIsStillKnown(string tier, bool known)
    {
        var u = body.U;
        var inspect = u.Static("Inspect", u.F.Void, Taking(tier, storage));
        var exchange = Replace(0, next);
        var block = Block(ArrayOf(first, second), Run(Call(inspect, null, Ref(array))),
            Declare(old, exchange), new ReturnStatement(Ref(old), first.Type));
        var result = Walk(block, first);

        Assert.Empty(result.Uses);
        Assert.Equal(known, result.Rows.Count == 0);
        if(!known)
        {
            Assert.Contains(result.Rows, row => row.Reason == RowReason.RetainedArrayLease && row.At == exchange);
        }
    }

    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, false)]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)]
    public void TheLoanFollowsItsOccupantAcrossASwapAndAnOwnerMove(bool swap, int position, bool valid)
    {
        var alias = body.U.Local("alias", first.Type, Holder.Borrowed);
        var moved = body.U.Local("moved", storage);
        var returned = Ref(old);
        var block = Block(Declare(alias, Ref(first)), ArrayOf(alias, second), swap ? Run(Swap()) : Block(),
            Declare(moved, Ref(array)), Declare(old, Replace(position, next, moved)), new ReturnStatement(returned, first.Type));
        var result = Walk(block, first);

        Assert.Empty(result.Uses);
        Assert.Equal(valid, result.Rows.Count == 0);
        if(!valid)
        {
            Assert.Same(returned, Assert.Single(result.Rows).At);
        }
    }

    [Fact]
    public void AConditionalSwapLosesTheProofAtTheJoin()
    {
        var flag = body.U.Local("flag", body.U.F.Model.Type("Boolean"));
        var exchange = Replace(0, next);
        var block = Block(ArrayOf(first, second), new IfStatement(Ref(flag), Block(Run(Swap())), null), Declare(old, exchange));
        var result = Walk(block);

        Assert.Same(exchange, Assert.Single(result.Rows).At);
    }

    [Fact]
    public void ANewWriteRestoresOneSlotAndKeepsTheUnknownLendersRestricted()
    {
        var u = body.U;
        var last = u.Written("last", first.Type, "borrowed");
        var change = u.Static("Change", u.F.Void, Taking("borrowed", storage));
        var early = OwnedSlotFragments.Access(Ref(first), u.F.Id);
        var block = Block(ArrayOf(first, second), Run(Call(change, null, Ref(array))),
            Run(Replace(0, next)), Declare(old, Replace(0, last)), Run(early), new ReturnStatement(Ref(old), first.Type));
        var result = WalkWith(block, body.View(block, first, second, next, last) with { ReturnedLoan = next, ReturnsWholeLoan = true });

        Assert.Empty(result.Rows);
        Assert.Same(early, Assert.Single(result.Uses).Use.At);
    }

    [Fact]
    public void EndingTheDisplacedLoanReleasesOnlyItsOwnLender()
    {
        var u = body.U;
        var early = OwnedSlotFragments.Access(Ref(first), u.F.Id);
        var stillHeld = OwnedSlotFragments.Access(Ref(next), u.F.Id);
        var block = Block(ArrayOf(first, second), Block(Declare(old, Replace(0, next)), Run(early)),
            Run(OwnedSlotFragments.Access(Ref(first), u.F.Id)), Run(stillHeld));
        var result = Walk(block);

        Assert.Empty(result.Rows);
        Assert.Equal([early, stillHeld], result.Uses.Select(refusal => refusal.Use.At));
        Assert.Empty(result.Exit.Grants);
    }

    [Fact]
    public void ALocalIndexUsesItsValueAtEachRead()
    {
        var i = body.U.Local("i", body.U.F.Int32);
        var left = Ref(i);
        var right = Ref(i);
        var block = Block(Declare(i, Literal(i.Type, 0)), Run(new ReplaceExpression(Node(), Slot(left), Ref(next), first.Type)),
            Run(StoreFragments.Assign(Ref(i), Literal(i.Type, 1))), Run(new ReplaceExpression(Node(), Slot(right), Ref(first), first.Type)));
        var graph = FlowGraphBuilder.Build(block);
        var resolve = SlotIndices.Resolve([(block, graph)], [.. graph.Blocks.SelectMany(part => part.Steps)], enclosing: null);

        Assert.Equal((Int128)0, resolve(left));
        Assert.Equal((Int128)1, resolve(right));
    }

    // A slot index read from a call with no written receiver is the value of an inherited default body only where
    // the body's own type cannot replace it (refinement-types Requirement 18).
    [Theory]
    [InlineData("class", 0)]
    [InlineData("abstract", null)]
    [InlineData("none", null)]
    public void ALocalIndexSetFromAnInheritedDefaultIsKnownOnlyInsideAConcreteType(string enclosing, int? expected)
    {
        var int32 = body.U.F.Int32;
        var sized = new AbstractType("ISized", "Probe", new Scope(null), null, null);
        var size = new Method("Size", int32, [], new MemberModifiers())
        {
            Body = Block(new ReturnStatement(Literal(int32, 0), int32)),
            DeclaringType = sized,
        };
        var i = body.U.Local("i", int32);
        var read = Ref(i);
        var call = new InvocationExpression(Node(), new MethodGroupExpression(Node(), null, size.Name, [size], null), [], int32, size, []);
        var block = Block(Declare(i, call), Run(new ReplaceExpression(Node(), Slot(read), Ref(next), first.Type)));
        var graph = FlowGraphBuilder.Build(block);
        MistType? holding = enclosing switch
        {
            "class" => Class("Small"),
            "abstract" => sized,
            _ => null,
        };
        var resolve = SlotIndices.Resolve([(block, graph)], [.. graph.Blocks.SelectMany(part => part.Steps)], holding);

        Assert.Equal((Int128?)expected, resolve(read));
    }

    private Walked Walk(Block block, LocalVariable? promised = null)
    {
        return WalkWith(block, body.View(block, first, second, next) with { ReturnedLoan = promised, ReturnsWholeLoan = promised is not null });
    }

    private LocalDeclarationStatement ArrayOf(LocalVariable a, LocalVariable b)
    {
        return Declare(array, new ArrayLiteralExpression(Node(), storage.TypeArguments[0], [Ref(a), Ref(b)], storage));
    }

    private IndexExpression Slot(Expression index, LocalVariable? source = null)
    {
        return new IndexExpression(Node(), Ref(source ?? array), index, storage.TypeArguments[0]);
    }

    private ReplaceExpression Replace(int index, LocalVariable replacement, LocalVariable? source = null)
    {
        return new ReplaceExpression(Node(), Slot(Literal(body.U.F.Int32, index), source), Ref(replacement), first.Type);
    }

    private SwapExpression Swap()
    {
        return new SwapExpression(Node(), Slot(Literal(body.U.F.Int32, 0)), Slot(Literal(body.U.F.Int32, 1)), body.U.F.Void);
    }
}