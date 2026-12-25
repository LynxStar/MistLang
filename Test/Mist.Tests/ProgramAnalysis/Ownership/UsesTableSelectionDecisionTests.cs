using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

// What a selection stands for is what its operands stand for, taken together (ownership-v3 Requirement 21.7). The
// oracle for each case is the same operand standing alone: a selection must neither invent a copy its operands do
// not stand for, nor lose one an operand does, nor turn a named place into a temporary the full expression ends.
[Trait("Tier", "2")]
public sealed class UsesTableSelectionDecisionTests
{
    private readonly StoreFragments f = new();
    private readonly UsesFragments u;
    private readonly LocalVariable g;
    private readonly LocalVariable k;

    public UsesTableSelectionDecisionTests()
    {
        u = f.U;
        g = u.Local("g", u.Gauge);
        k = u.Local("k", u.F.Int32);
    }

    [Fact]
    public void ASelectionOfOperandsThatStandForNothingStandsForNothingButOneThatMayYieldACopyStandsForTheCopy()
    {
        var failed = Switch(Ref(k), u.F.Engine, Arm(Test(u.F.Int32), Failed()), Arm(Any(u.F.Int32), Failed()));
        var partly = Switch(Ref(k), u.F.Engine, Arm(Test(u.F.Int32), Failed()), Arm(Any(u.F.Int32), Absent()));

        Assert.Equal("Nothing", f.Stood(failed));
        Assert.Equal("Copy", f.Stood(partly));
        Assert.Equal(Refused(Leased(Failed())), Refused(Leased(failed)));
        Assert.Empty(Refused(Leased(failed)));
        Assert.Equal(Refused(Leased(Absent())), Refused(Leased(partly)));
        Assert.Equal([RowReason.LeaseOfUnownedValue], Refused(Leased(partly)));
    }

    [Fact]
    public void AnArmThatMayYieldItsOwnNameOrAnOuterOneStandsForBothPlacesAndTheFullExpressionEndsOnlyItsOwnName()
    {
        var m = u.Local("m", u.Gauge);
        var o = u.Local("o", u.Gauge);
        var owning = Arm(Test(u.Gauge, m, moves: true), Switch(Ref(k), u.Gauge, Arm(Test(u.F.Int32), Ref(m)), Arm(Any(u.F.Int32), Ref(o))));
        var switched = Switch(Ref(g), u.Gauge, owning);
        var look = Run(Call(f.S.Sink("frozen", u.Gauge), null, switched));
        var after = Run(Call(f.S.Sink("frozen", u.Gauge), null, Ref(o)));

        var ended = f.At(look, kind: FlowStepKind.End).SelectMany(call => call.Uses).Where(use => use.Action == UseAction.End).Select(use => use.Place).ToList();
        var walked = f.Walk(HandBuiltModel.Block(Declare(g, New(u.Gauge, null, [])), Declare(o, New(u.Gauge, null, [])), look, after));

        Assert.Equal("Places m o", f.Stood(switched));
        Assert.Equal("Temporary m", f.Stood(owning, switched));
        Assert.Contains(new Place(m), ended);
        Assert.DoesNotContain(new Place(o), ended);
        Assert.Empty(walked.Uses);
        Assert.Empty(walked.Rows);
    }

    private static ErrorExpression Failed()
    {
        return new ErrorExpression(HandBuiltModel.Node());
    }

    private VoidLiteralExpression Absent()
    {
        return new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, u.F.Engine);
    }

    private ImmutableArray<Call> Leased(Expression value)
    {
        return f.S.Declared(Declare(u.Local("v", u.F.Engine, Holder.Frozen), value));
    }
}