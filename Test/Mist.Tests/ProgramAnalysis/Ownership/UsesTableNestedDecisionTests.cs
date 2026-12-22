using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableNestedDecisionTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;
    private readonly LocalVariable e;
    private readonly LocalVariable t;

    public UsesTableNestedDecisionTests()
    {
        u = n.U;
        e = u.Local("e", u.F.Engine);
        t = u.Local("t", u.Pending);
    }

    [Theory]
    [InlineData(true, SubstructuralDiscipline.None, false)]
    [InlineData(true, SubstructuralDiscipline.None, true)]
    [InlineData(true, SubstructuralDiscipline.Linear, false)]
    [InlineData(true, SubstructuralDiscipline.Linear, true)]
    [InlineData(false, SubstructuralDiscipline.None, false)]
    [InlineData(false, SubstructuralDiscipline.None, true)]
    public void AMethodNamedAsAValueRefusesCaptureOfAnOwnedStructLocal(bool owned, SubstructuralDiscipline discipline, bool group)
    {
        var type = UsesFragments.Struct("Counter", new MemberModifiers { IsOwned = owned, Discipline = discipline });
        _ = OwnedSlotFragments.Hold(type, "Value", u.F.Int32);
        var local = u.Local("m", type);
        var receiver = UsesFragments.Ref(local);
        var method = u.Method(type, "Read", u.F.Int32, ThisTier.ReadonlyRef);
        Expression named = group
            ? new MethodGroupExpression(HandBuiltModel.Node(), receiver, method.Name, [method], null)
            : new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, new FunctionType([], u.F.Int32));
        var step = new FlowStep(FlowStepKind.Evaluate, named);
        var view = u.View(named);
        var refused = UsesTable.Of(step, view).SelectMany(call => call.Refused);

        if(!owned)
        {
            Assert.Empty(refused);
            return;
        }

        var row = Assert.Single(refused);
        var found = Assert.Single(OwnershipReports.Of(step, new StepRefusals([], [row]), view));

        Assert.Equal(new RowRefusal(RowReason.Captured, receiver, local), row);
        Assert.Equal("MIST0269", found.Descriptor.Number.Value);
        Assert.Same(receiver.Node, found.At);
        Assert.Equal(["owned", "m", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], ReportFragments.Args(found));
    }

    [Theory]
    [InlineData("Borrowed")]
    [InlineData("Frozen")]
    [InlineData("ReadonlyRef")]
    public void AFunctionCannotCaptureALeaseOfACopyableOwnedStruct(string tier)
    {
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var lease = u.Local("lease", plain, Enum.Parse<Holder>(tier));
        var need = NestedFragments.Needing(new Need(lease, Holder.ReadonlyRef, AsLeaseArgument: false));
        var lambda = n.Lambda(need);
        var function = LendFragments.Local("Read", u.F.Int32, HandBuiltModel.Block());
        _ = n.Signed(function.Function, need);

        Assert.Equal(new RowRefusal(RowReason.Captured, lambda, lease), Assert.Single(Assert.Single(n.At(lambda)).Refused));
        Assert.Equal(new RowRefusal(RowReason.Captured, function, lease), Assert.Single(Assert.Single(n.At(function)).Refused));
    }

    [Fact]
    public void TheLeaseTheOperandOfAFunctorThatDoesNotLiftTakesIsTheCallersAndAMoveByItIsStillRefused()
    {
        var poll = n.Static("Poll", u.Pending, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var spawn = n.Static("Spawn", u.Pending, MemberSignature.Nothing, UsesFragments.Taking("owned", u.F.Engine));
        var lent = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(poll, null, UsesFragments.Ref(e)), u.Pending, isLift: false);
        var moved = UsesFragments.Ref(e);
        var taking = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(spawn, null, moved), u.Pending, isLift: false);
        var body = HandBuiltModel.Block(LendFragments.Declare(t, lent));

        var called = Assert.Single(Assert.Single(n.At(lent.Operand, body)).Uses);

        Assert.Empty(n.At(lent, body));
        Assert.Equal((new Place(e), UseAction.Freeze, t), (called.Place, called.Action, called.Until));
        Assert.True(UsesTable.BindsPendingTask(t, n.View(body)));
        Assert.Equal<RowRefusal>(
            [new RowRefusal(RowReason.Captured, moved, e)], Assert.Single(n.At(taking, HandBuiltModel.Block(LendFragments.Declare(t, taking)))).Refused);
    }

    [Fact]
    public void AFunctionValueNamedOnAnOwnedTemporaryCapturesThatTemporary()
    {
        var make = n.Static("Make", u.F.Engine, MemberSignature.Nothing);
        var run = u.Method(u.F.Engine, "Run", u.F.Int32, ThisTier.Borrowed);
        var receiver = UsesFragments.Call(make, null);
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, run, u.Top);

        var refused = Assert.Single(UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, named), u.View(named)).SelectMany(call => call.Refused));

        Assert.Equal(new RowRefusal(RowReason.Captured, receiver, receiver), refused);
        Assert.Null(refused.CapturedField);
        Assert.False(refused.HasReceiverAlternatives);
    }
}