using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class IndexHandoffLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshIndexIsHeldOnlyWhileTheStoredValueCanStillLeave(bool mayThrow)
    {
        var fresh = f.New(1, f.Shared);
        Expression value = mayThrow ? f.Call(f.Risky) : HandBuiltModel.Literal(f.Int32, 2);
        var store = new AssignmentExpression(HandBuiltModel.Node(), Access(fresh), value, f.Int32);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(store)));

        Assert.Equal(mayThrow, plan.HoldsOperand(fresh));
        Assert.Equal(mayThrow ? [new LifetimeMark(fresh, Owned: false)] : [], plan.MarksAfter(value));
    }

    [Fact]
    public void AReadHandsItsFreshIndexStraightToTheGetter()
    {
        var fresh = f.New(1, f.Shared);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(f.Local("found", f.Int32), Access(fresh))));

        Assert.False(plan.HoldsOperand(fresh));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadModifyWriteKeepsTheIndexBothAccessorsBorrow(bool coalescing)
    {
        var fresh = f.New(1, f.Shared);
        var access = Access(fresh);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(Update(access, coalescing))));

        Assert.True(plan.IsRepeated(access));
        Assert.True(plan.HoldsOperand(fresh));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AReadModifyWriteHoldsNothingForAStructEachAccessorGetsItsOwnCopyOf(bool optional, bool coalescing)
    {
        var given = Given(optional ? f.Optional(f.Coin()) : f.Coin());
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(Update(Access(given), coalescing))));

        Assert.False(plan.HoldsOperand(given));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadModifyWriteHoldsAnIndexThatMayBeAReference(bool open)
    {
        var given = Given(open ? f.Open() : f.Model.Interner.GetOrCreateUnionType([f.Shared, f.Coin(), f.Void]));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(Update(Access(given), coalescing: false))));

        Assert.True(plan.HoldsOperand(given));
        Assert.True(plan.HoldsForAccessors(given));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    public void AnAccessorEndsTheIndexItTakesByValue(OwnershipKind ownership, bool ends)
    {
        var indexer = Taking(Owned("key", f.Shared, ownership), HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 1))));

        Assert.Equal(ends ? ["key"] : [], PurityJudge.ExitDrops(new FlowGraphs(), indexer.Getter!.Body!, indexer).Select(exit => exit.Name));
    }

    [Fact]
    public void AnAccessorThatHandsItsIndexOnOwesNothingForIt()
    {
        var parameter = new Parameter("key", f.Shared);
        var take = new Method("Keep", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var indexer = Taking(parameter, HandBuiltModel.Block(Run(f.Call(take, Ref(parameter))), Return(HandBuiltModel.Literal(f.Int32, 1))));

        Assert.Empty(PurityJudge.ExitDrops(new FlowGraphs(), indexer.Getter!.Body!, indexer));
    }

    private Expression Update(IndexExpression access, bool coalescing)
    {
        var one = HandBuiltModel.Literal(f.Int32, 1);
        return coalescing
            ? new AssignmentExpression(HandBuiltModel.Node(), access, one, f.Int32, isCoalescing: true)
            : new CompoundAssignmentExpression(HandBuiltModel.Node(), access, BinaryOperatorKind.Add, one, f.Int32, null, IncrementForm.None);
    }

    private InvocationExpression Given(IMistType type)
    {
        return f.Call(new Method("Give", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
    }

    private IndexExpression Access(Expression index)
    {
        var parameter = new Parameter("key", index.Type);
        return new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("sink", f.Sink)), index, f.Int32)
        {
            Indexer = Taking(parameter, HandBuiltModel.Block()),
            ParameterType = parameter.Type,
        };
    }

    private Indexer Taking(Parameter parameter, Block getter)
    {
        return new Indexer(f.Int32, [parameter], default)
        {
            DeclaringType = f.Sink,
            DeclarationNode = HandBuiltModel.Node(),
            Getter = new PropertyAccessor { Body = getter },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
    }
}