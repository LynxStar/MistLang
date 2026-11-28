using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PendingTaskFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Where a lift evaluates its call's operands, as <see cref="LiftOperands.Of"/> decides it: at the lift, left to right, when
/// the call takes ownership of one or is given a copy made for it, and never by copying an operand passed by location.
/// </summary>
[Trait("Tier", "1")]
public sealed class LiftOperandTests
{
    private readonly PendingTaskFragments f = new();
    private readonly LocalVariable e;
    private readonly LocalVariable x;

    public LiftOperandTests()
    {
        e = Local("e", f.Owned.Engine, infers: true);
        x = Local("x", f.Owned.Engine, infers: true);
    }

    [Fact]
    public void ACallThatOnlyLendsRunsWhollyInItsTask()
    {
        var measure = Static("Measure", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Borrowed));

        Assert.Null(LiftOperands.Of(Lift(Call(measure, Ref(e))), new ThisTiers()));
    }

    [Fact]
    public void ACallThatTakesAnOperandHasEveryOperandEvaluatedAtTheLiftInOrder()
    {
        var two = Static("Two", f.Owned.Int32, Tiered("a", f.Owned.Engine, OwnershipKind.Owned), Tiered("b", f.Owned.Engine, OwnershipKind.Borrowed));
        var first = Ref(e);
        var second = Ref(x);

        Assert.Equal([first, second], LiftOperands.Of(Lift(Call(two, first, second)), new ThisTiers()));
    }

    [Fact]
    public void ACloneMadeForTheCallIsEvaluatedAtTheLift()
    {
        var measure = Static("Measure", f.Owned.Int32, Tiered("v", f.Owned.Vec2, OwnershipKind.Borrowed));
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(Local("v", f.Owned.Vec2, infers: true)));

        Assert.Equal([copy], LiftOperands.Of(Lift(Call(measure, copy)), new ThisTiers()));
    }

    [Fact]
    public void AReceiverIsEvaluatedBeforeTheArguments()
    {
        var absorb = f.Owned.Method(f.Owned.Engine, "Absorb", ThisTier.Borrowed, Tiered("other", f.Owned.Engine, OwnershipKind.Owned));
        var receiver = Ref(x);
        var argument = Ref(e);

        Assert.Equal([receiver, argument], LiftOperands.Of(Lift(CallOn(receiver, absorb, 0, argument)), new ThisTiers()));
    }

    [Fact]
    public void AConstantOperandIsLeftToItsTask()
    {
        var spend = Static("Spend", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Owned), Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted));
        var taken = Ref(e);

        Assert.Equal([taken], LiftOperands.Of(Lift(Call(spend, taken, HandBuiltModel.Literal(f.Owned.Int32, 5))), new ThisTiers()));
    }

    [Theory]
    [InlineData("a slot borrow of a static field")]
    [InlineData("a slot borrow of a local")]
    [InlineData("a struct receiver")]
    [InlineData("a slot borrow of a field of a class")]
    public void AnOperandPassedByLocationIsNeverCopied(string operand)
    {
        var rig = Local("r", f.Owned.Rig, infers: true);
        var v = Local("v", f.Owned.Vec2, infers: true);
        var taken = Ref(e);
        var (call, expected) = operand switch
        {
            "a slot borrow of a local" => (Call(Swap(), taken, Ref(x)), new Expression[] { taken }),
            "a slot borrow of a static field" => (Call(Swap(), taken, Access(new TypeReferenceExpression(HandBuiltModel.Node(), f.Owned.Rig), Spare())), [taken]),
            "a struct receiver" => (CallOn(Ref(v), f.Owned.Method(f.Owned.Vec2, "Absorb", ThisTier.Borrowed, Tiered("e", f.Owned.Engine, OwnershipKind.Owned)), 0, taken), [taken]),
            _ => Holder(Ref(rig), taken),
        };

        Assert.Equal(expected, LiftOperands.Of(Lift(call), new ThisTiers()));
    }

    private (InvocationExpression Call, Expression[] Expected) Holder(LocalReferenceExpression holder, Expression taken)
    {
        return (Call(Swap(), taken, Access(holder, f.Owned.First)), [taken, holder]);
    }

    private Field Spare()
    {
        return new Field("Spare", f.Owned.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Owned.Rig };
    }

    private Method Swap()
    {
        return Static("Swap", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Owned), Tiered("s", f.Owned.Engine, OwnershipKind.Borrowed, isRef: true));
    }

    private AsyncExpression Lift(Expression call)
    {
        return new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: true);
    }
}