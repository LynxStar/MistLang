using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CheckFragments;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "3")]
public sealed class OwnershipCheckAnalyzerTests
{
    private readonly CheckFragments c = new();
    private readonly UsesFragments u;
    private readonly Method tune;
    private readonly Method sink;

    public OwnershipCheckAnalyzerTests()
    {
        u = c.U;
        tune = c.On("Tune", Run(StoreFragments.Assign(OwnedSlotFragments.Access(c.This, u.V), HandBuiltModel.Literal(u.F.Int32, 1L))));
        sink = c.Static("Sink", [Lent("taken", "owned", u.Gauge)]);
    }

    [Fact]
    public void AUseTheCalleesInferredLevelRefusesIsReportedOnceAtTheCallersOperand()
    {
        var g = Lent("g", "frozen", u.Gauge);
        _ = c.Static("Caller", [g], Run(UsesFragments.Call(tune, At(g, 21))));

        var found = Assert.Single(c.Analyze());

        Assert.Same(D.ThisTierMismatch, found.Descriptor);
        Assert.Equal(21, Offset(found));
        Assert.Equal("Cannot call 'Tune', which requires borrowed access to 'this': the receiver 'g' provides frozen access.", found.Message);
    }

    [Fact]
    public void ALocalNoTierFitsIsReportedAtTheFirstUseThatReadonlyRefRefuses()
    {
        var g = Lent("g", "frozen", u.Gauge);
        var a = new LocalVariable("a", u.Gauge);
        var peek = c.On("Peek");
        _ = c.Static(
            "Caller", [g], new LocalDeclarationStatement(a, At(g, 30)), Run(UsesFragments.Call(peek, At(a, 31))), Run(UsesFragments.Call(sink, null, At(a, 33))), Run(UsesFragments.Call(tune, At(a, 35))));

        var unfit = Assert.Single(c.Analyze(), found => ReferenceEquals(found.Descriptor, D.NoTierFits));

        Assert.Equal(33, Offset(unfit));
        Assert.Contains("'a'", unfit.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSameFindingOnTwoStepsOfOneBodyIsOneDiagnostic()
    {
        var g = Lent("g", "owned", u.Gauge);
        var target = OwnedSlotFragments.Access(At(g, 40), u.Inner);
        var caller = c.Static("Caller", [g], Run(UsesFragments.Call(sink, null, At(g, 39))), Run(StoreFragments.Assign(target, UsesFragments.New(u.F.Engine, null, []), isCoalescing: true)));

        var steps = Assert.Single(c.Results().Under(caller.Body!)).Found.Uses.Where(use => ReferenceEquals(use.Refusal.Use.At, target)).Select(use => use.Step.Kind);
        var found = Assert.Single(c.Analyze());

        Assert.Equal([FlowStepKind.Run, FlowStepKind.Evaluate], steps);
        Assert.Same(D.UseAfterMove, found.Descriptor);
        Assert.Equal("Variable 'g' has been moved and cannot be accessed here.", found.Message);
    }

    [Fact]
    public void AFindingAboutAnExpressionTheBinderRefusedIsNotReportedAgain()
    {
        var failed = Lent("failed", "frozen", u.Gauge, isFailed: true);
        var g = Lent("g", "frozen", u.Gauge);
        _ = c.Static("Caller", [failed, g], Run(UsesFragments.Call(tune, At(failed, 50))), Run(UsesFragments.Call(tune, At(g, 51))));

        Assert.Equal(51, Offset(Assert.Single(c.Analyze())));
    }

    [Fact]
    public void AUseOfThisTheMembersWrittenLevelRefusesNamesThatMemberAndTheLevelItWrites()
    {
        var bend = c.Static("Bend", [Lent("e", "borrowed", u.F.Engine)]);
        var self = new ThisExpression(HandBuiltModel.Node(), u.Gauge);
        var inner = new MemberAccessExpression(HandBuiltModel.Node(60), self, u.Inner.Name, u.Inner.Type, member: new FieldResult(u.Inner, u.Gauge, []));
        _ = c.Leveled("Look", ThisTier.Frozen, Run(UsesFragments.Call(bend, null, inner)));

        var found = Assert.Single(c.Analyze());

        Assert.Same(D.ThisTierInsufficient, found.Descriptor);
        Assert.Equal(60, Offset(found));
        Assert.Equal("Method 'Look' declares 'with frozen' but its body requires at least borrowed access to 'this'.", found.Message);
    }

    [Fact]
    public void AnOrdinaryClonesReturnOfAFieldIsReportedAtThatReturn()
    {
        var self = new ThisExpression(HandBuiltModel.Node(), u.Meter);
        var hits = new MemberAccessExpression(HandBuiltModel.Node(80), self, u.Hits.Name, u.Hits.Type, member: new FieldResult(u.Hits, u.Meter, []));
        var clone = c.Clone(u.Meter, hits);

        var found = Assert.Single(c.Analyze(clone), diagnostic => ReferenceEquals(diagnostic.Descriptor, D.CloneReturnNotFresh));

        Assert.Equal(80, Offset(found));
        Assert.Contains("the return reads field 'this.Hits'", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheBodiesOfTheScopeBeingJudgedAreReported()
    {
        var g = Lent("g", "frozen", u.Gauge);
        var h = Lent("h", "frozen", u.Gauge);
        var judged = c.Static("Judged", [g], Run(UsesFragments.Call(tune, At(g, 70))));
        _ = c.Static("Elsewhere", [h], Run(UsesFragments.Call(tune, At(h, 71))));

        Assert.Equal(70, Offset(Assert.Single(c.Analyze(judged))));
        Assert.Equal([70, 71], c.Analyze().Select(Offset));
    }

    private static LocalReferenceExpression At(LocalVariable local, int offset)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }

    private static int Offset(Diagnostic found)
    {
        return Assert.IsType<SourceRange>(found.Location).Offset;
    }
}