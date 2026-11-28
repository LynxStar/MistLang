using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PendingTaskFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 12.3 as <see cref="AsyncUses"/> decides it: a task body uses an owned value or a lease of its
/// enclosing scope only as an operand its task lends, and <see cref="PendingLoans"/> holds what a lift or a block lends.
/// </summary>
[Trait("Tier", "1")]
public sealed class AsyncUseDecisionTests
{
    private readonly PendingTaskFragments f = new();
    private readonly LocalVariable e;
    private readonly Method measure;
    private readonly Method consume;
    private readonly Method pick;
    private readonly Method share;
    private readonly Method bump;

    public AsyncUseDecisionTests()
    {
        e = Local("e", f.Owned.Engine, infers: true);
        measure = Static("Measure", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Borrowed));
        consume = Static("Consume", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Owned));
        pick = Static("Pick", f.Owned.Engine, Tiered("e", f.Owned.Engine, OwnershipKind.Borrowed));
        share = Static("Share", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Unrestricted));
        bump = Static("Bump", f.Owned.Int32, Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted, isRef: true));
    }

    [Theory]
    [InlineData("an argument the call borrows", true)]
    [InlineData("an argument the call takes", true)]
    [InlineData("a clone made at the lift for the call to take", true)]
    [InlineData("the holder of a field the call borrows", true)]
    [InlineData("the holder of a value the call changes by location", false)]
    [InlineData("the receiver of the call", true)]
    [InlineData("an argument of a nested call", false)]
    [InlineData("an operand that is no call", false)]
    [InlineData("an argument handed out as a shared reference", false)]
    public void ALiftUsesAnEnclosingOwnedValueOnlyAsAnOperandOfItsCall(string use, bool admitted)
    {
        var rig = Local("r", f.Owned.Rig, infers: true);
        var used = Ref(use == "the holder of a field the call borrows" ? rig : e);
        Expression operand = use switch
        {
            "an argument the call borrows" => Call(measure, used),
            "an argument the call takes" => Call(consume, used),
            "a clone made at the lift for the call to take" => Call(consume, new CloneExpression(HandBuiltModel.Node(), used)),
            "the holder of a field the call borrows" => Call(measure, Access(used, f.Owned.First)),
            "the holder of a value the call changes by location" => Call(bump, Access(used, f.Owned.Rpm)),
            "the receiver of the call" => CallOn(used, f.Owned.Rev),
            "an argument of a nested call" => Call(consume, Call(pick, used)),
            "an operand that is no call" => Access(used, f.Owned.Rpm),
            _ => Call(share, used),
        };
        var lift = new AsyncExpression(HandBuiltModel.Node(), operand, f.Task, isLift: true);

        Assert.Equal(admitted, AsyncUses.Admits(used, lift, new ThisTiers()));
    }

    [Theory]
    [InlineData("an argument a call borrows", true)]
    [InlineData("the receiver a call borrows", true)]
    [InlineData("an argument of a lift the block awaits", true)]
    [InlineData("an argument a call takes", false)]
    [InlineData("a clone made in the block for a call", false)]
    [InlineData("the holder of a value a call changes by location", false)]
    [InlineData("a value the block stores", false)]
    public void AnAsyncBlockUsesAnEnclosingOwnedValueOnlyAsWhatItsCallsLend(string use, bool admitted)
    {
        var used = Ref(e);
        Statement statement = use switch
        {
            "an argument a call borrows" => Run(Call(measure, used)),
            "the receiver a call borrows" => Run(CallOn(used, f.Owned.Rev)),
            "an argument of a lift the block awaits" => Run(f.Await(new AsyncExpression(HandBuiltModel.Node(), Call(measure, used), f.Task, isLift: true))),
            "an argument a call takes" => Run(Call(consume, used)),
            "a clone made in the block for a call" => Run(Call(measure, new CloneExpression(HandBuiltModel.Node(), used))),
            "the holder of a value a call changes by location" => Run(Call(bump, Access(used, f.Owned.Rpm))),
            _ => Declare(Local("x", f.Owned.Engine, infers: true), used),
        };
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(statement), f.Task, isValueTask: false);

        Assert.Equal(admitted, AsyncUses.Admits(used, block, new ThisTiers()));
    }

    [Theory]
    [InlineData("a bare call", true)]
    [InlineData("an argument", true)]
    [InlineData("a field read", false)]
    public void ALiftUsesThisOnlyAsAnOperandOfItsCall(string use, bool admitted)
    {
        var read = f.Owned.Method(f.Owned.Engine, "Look", ThisTier.ReadonlyRef);
        var self = This(f.Owned.Engine);
        Expression used = use switch
        {
            "a bare call" => Call(read),
            "an argument" => self,
            _ => Read(f.Owned.Rpm),
        };
        var operand = use == "an argument" ? Call(measure, self) : used;
        var lift = new AsyncExpression(HandBuiltModel.Node(), operand, f.Task, isLift: true);

        Assert.Equal(admitted, AsyncUses.Admits(used, lift, new ThisTiers()));
    }

    [Fact]
    public void ALiftHoldsWhatItsCallLends()
    {
        var argument = Ref(e);
        var lift = new AsyncExpression(HandBuiltModel.Node(), Call(measure, argument), f.Task, isLift: true);

        Assert.Equal([new PendingOperand(argument, OwnershipFlow.Lease.Borrowed)], PendingLoans.Operands(lift, new ThisTiers()));
    }

    [Fact]
    public void ALiftHoldsNothingOfWhatItsCallTakes()
    {
        var lift = new AsyncExpression(HandBuiltModel.Node(), Call(consume, Ref(e)), f.Task, isLift: true);

        Assert.Empty(PendingLoans.Operands(lift, new ThisTiers()));
    }

    [Fact]
    public void AnAsyncBlockHoldsWhatItsCallsLendOfWhatItDoesNotDeclare()
    {
        var first = Ref(e);
        var second = Ref(e);
        var inner = Local("x", f.Owned.Engine, infers: true);
        var body = HandBuiltModel.Block(Run(Call(measure, first)), Declare(inner, New(f.Owned.Engine)), Run(Call(measure, Ref(inner))), Run(Call(measure, second)));
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), body, f.Task, isValueTask: false);

        Assert.Equal([first, second], PendingLoans.Operands(block, new ThisTiers()).Select(lent => lent.Operand));
    }
}