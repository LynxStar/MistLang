using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableEndDecisionTests
{
    private readonly StatementUsesFragments s = new();
    private readonly UsesFragments u;
    private readonly LocalVariable k;

    public UsesTableEndDecisionTests()
    {
        u = s.U;
        k = u.Local("k", u.Blade);
    }

    [Fact]
    public void ABorrowedNameOfAStructThatAPatternBindsIsALeaseAndOnlyADeclaredOneEndsTheCopyItHolds()
    {
        var bound = u.Local("n", u.Blade, Holder.Borrowed);
        var declared = u.Local("b", u.Blade, Holder.Borrowed);
        var tested = new IfStatement(
            new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(k), Test(u.Blade, bound), u.F.Int32), HandBuiltModel.Block(), null, conditionBinds: true);
        var block = HandBuiltModel.Block(StatementUsesFragments.Declare(declared, UsesFragments.Ref(k)));

        Assert.Equal([["~n"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, tested)));
        Assert.Equal([["~Block"], ["~b", "b:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.Leave, block)));
    }

    [Fact]
    public void ATemporaryThatSeveralNodesOfAStatementStandForEndsOnceWhereTheStatementEnds()
    {
        var fresh = UsesFragments.New(u.Gauge, null, []);
        var chosen = Switch(UsesFragments.Ref(k), u.Gauge, Arm(Any(u.Blade), fresh));
        var polled = StatementUsesFragments.Run(UsesFragments.Call(s.Sink("frozen", u.Gauge), null, chosen));
        var view = s.View(polled);

        Assert.Equal((StandsAs.Temporary, new Place(fresh)), (UsesTable.Operand(chosen, view).As, Assert.Single(UsesTable.Operand(chosen, view).Places)));
        Assert.Equal((StandsAs.Temporary, new Place(fresh)), (UsesTable.Operand(fresh, view).As, Assert.Single(UsesTable.Operand(fresh, view).Places)));
        Assert.Equal([["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, polled)));
    }

    [Fact]
    public void AStatementEndsNoTemporaryOfALambdaOrAnAsyncBlockItMakesSinceEachBodyEndsItsOwn()
    {
        var inner = UsesFragments.Call(s.Sink("frozen"), null, UsesFragments.New(u.F.Engine, null, []));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], inner, null, isStatic: false, u.Top);
        var block = new AsyncBlockExpression(
            HandBuiltModel.Node(), HandBuiltModel.Block(StatementUsesFragments.Run(UsesFragments.Call(s.Sink("frozen"), null, UsesFragments.New(u.F.Engine, null, [])))), u.Pending, isValueTask: false);

        Assert.Empty(s.At(FlowStepKind.End, StatementUsesFragments.Run(lambda)));
        Assert.Empty(s.At(FlowStepKind.End, StatementUsesFragments.Run(block)));
        Assert.Equal([["tmp:End"]], StatementUsesFragments.Told(s.At(FlowStepKind.End, inner)));
    }
}