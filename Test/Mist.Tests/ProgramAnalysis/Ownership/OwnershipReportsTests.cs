using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.ReportFragments;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipReportsTests
{
    private readonly ReportFragments r = new();
    private readonly LocalVariable g;
    private readonly LocalReferenceExpression gRef;

    public OwnershipReportsTests()
    {
        g = r.Local("g");
        gRef = Ref(g, 7);
    }

    private static void Pinned(Action report, string descriptor)
    {
        var missing = Assert.Throws<NotSupportedException>(report);

        Assert.Contains(descriptor, missing.Message, StringComparison.Ordinal);
    }

    private static Refusal Beside(Use later, Use earlier)
    {
        return new Refusal(later, Beside: earlier);
    }

    [Fact]
    public void AUseOfAMovedPlaceIsUseAfterMoveAtTheOperandNamingThePlace()
    {
        var found = Single(new Refusal(Use(new Place(g), UseAction.Read, gRef), Moved: new Place(g), MovedAt: gRef), r.View());

        Assert.Same(D.UseAfterMove, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["g", "moved"], Args(found));
        Assert.Same(gRef, Assert.Single(found.About));
    }

    [Fact]
    public void AUseOfAFieldOfAMovedValueNamesTheValueThatWasMoved()
    {
        var found = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Read, gRef), Moved: new Place(g), MovedAt: gRef), r.View());

        Assert.Equal(["g", "moved"], Args(found));
    }

    [Fact]
    public void AUseRefusedByAGrantIsALeaseViolationNamingTheActionAndTheGrantsTier()
    {
        var grant = new Grant(new Place(g), Holder.Borrowed, g, gRef);
        var found = Single(new Refusal(Use(new Place(g), UseAction.Move, gRef), Lent: grant), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["g", "move", "borrowed"], Args(found));
    }

    [Fact]
    public void AReceiverRefusedByItsHoldersTierIsThisTierInsufficientWhoseMemberNoFindingCarries()
    {
        var f = r.Local("f", Holder.Frozen);

        Pinned(() => Single(new Refusal(Use(new Place(f), UseAction.Borrow, Ref(f), Holder.Frozen, UseRole.Receiver), Holder: Holder.Frozen), r.View()), nameof(D.ThisTierInsufficient));
    }

    [Fact]
    public void AReceiverThatWouldConsumeAnInstalledValueIsStillThisTierInsufficient()
    {
        var c = r.Local("c", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), c);

        Pinned(() => Single(new Refusal(Use(new Place(c), UseAction.Move, scope.Value, Holder.Borrowed, UseRole.Receiver), Holder: Holder.Borrowed), r.View(scope)), nameof(D.ThisTierInsufficient));
    }

    [Fact]
    public void AnOperandLentBelowWhatItsParameterNeedsIsIncompatibleLendWhoseParameterNoFindingCarries()
    {
        var f = r.Local("f", Holder.Frozen);

        Pinned(() => Single(new Refusal(Use(new Place(f), UseAction.Borrow, Ref(f), Holder.Frozen), Holder: Holder.Frozen), r.View()), nameof(D.IncompatibleLend));
    }

    [Fact]
    public void AWriteThroughAFrozenLeaseIsWriteThroughReadingLease()
    {
        var f = r.Local("f", Holder.Frozen);
        var at = Ref(f, 9);
        var found = Single(new Refusal(Use(Under(f, r.V), UseAction.Write, at, Holder.Frozen), Holder: Holder.Frozen), r.View());

        Assert.Same(D.WriteThroughReadingLease, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["write to", "f.V", "'f'", "frozen"], Args(found));
    }

    [Fact]
    public void AWriteThroughAReadonlyRefLeaseNamesThatTier()
    {
        var v = r.Local("v", Holder.ReadonlyRef);
        var found = Single(new Refusal(Use(Under(v, r.V), UseAction.Write, Ref(v), Holder.ReadonlyRef), Holder: Holder.ReadonlyRef), r.View());

        Assert.Equal(["write to", "v.V", "'v'", "readonly ref"], Args(found));
    }

    [Fact]
    public void AMoveFromALeaseNameIsLentReferenceEscapesWhoseDestinationNoFindingCarries()
    {
        var b = r.Local("b", Holder.Borrowed);

        Pinned(() => Single(new Refusal(Use(new Place(b), UseAction.Move, Ref(b), Holder.Borrowed), Holder: Holder.Borrowed), r.View()), nameof(D.LentReferenceEscapes));
    }

    [Fact]
    public void AMoveOutOfAFieldIsMoveOutOfOwningSlotAndNamesTheExchangeOperators()
    {
        var found = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Move, gRef), Holder: Holder.Owner), r.View());

        Assert.Same(D.MoveOutOfOwningSlot, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["move", "g.Inner"], Args(found)[..2]);
        Assert.Contains("':='", Args(found)[2], StringComparison.Ordinal);
        Assert.Contains("'=:'", Args(found)[2], StringComparison.Ordinal);
    }

    [Fact]
    public void AMoveFromABorrowedRefParameterIsMoveOutOfOwningSlotAsRequirement9Point1Asks()
    {
        var p = r.Local("p", Holder.BorrowedRef);
        var found = Single(new Refusal(Use(new Place(p), UseAction.Move, Ref(p), Holder.BorrowedRef), Holder: Holder.BorrowedRef), r.View());

        Assert.Same(D.MoveOutOfOwningSlot, found.Descriptor);
        Assert.Equal(["move", "p"], Args(found)[..2]);
    }

    [Fact]
    public void AMoveThroughTheBindingOfAWithScopeIsInstalledValueConsumed()
    {
        var c = r.Local("c", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), c);
        var at = Ref(c, 11);
        var found = Single(new Refusal(Use(new Place(c), UseAction.Move, at, Holder.Borrowed), Holder: Holder.Borrowed), r.View(scope));

        Assert.Same(D.InstalledValueConsumed, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["move", "c"], Args(found));
    }

    [Fact]
    public void ASecondInstallationOfAnInstalledValueIsInstalledValueConsumed()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Borrowed);
        var found = Single(new Refusal(Use(new Place(installed), UseAction.Move, gRef, Holder.Borrowed, UseRole.Installed), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.InstalledValueConsumed, found.Descriptor);
        Assert.Equal(["move", "the value this 'with' installs"], Args(found));
    }

    [Fact]
    public void ASlotBorrowOfAnInstalledValueIsInstalledValueConsumed()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Borrowed);
        var found = Single(new Refusal(Use(new Place(installed), UseAction.SlotBorrow, gRef, Holder.Borrowed), Holder: Holder.Borrowed), r.View());

        Assert.Equal(["lend the slot of", "the value this 'with' installs"], Args(found));
    }

    [Fact]
    public void AChangingContextReadUnderAFrozenInstallationIsNotInstalledValueConsumed()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Frozen);

        Pinned(() => Single(new Refusal(Use(new Place(installed), UseAction.Borrow, gRef, Holder.Frozen, UseRole.Installed), Holder: Holder.Frozen), r.View()), nameof(D.IncompatibleLend));
    }

    [Fact]
    public void AMovingPatternOnALeaseIsMovingPatternSourceNotOwner()
    {
        var b = r.Local("b", Holder.Borrowed);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"), moves: true);
        var at = Ref(b, 13);
        var found = Single(new Refusal(Use(new Place(b), UseAction.Move, at, Holder.Borrowed), Holder: Holder.Borrowed), r.View(), new FlowStep(FlowStepKind.Run, pattern));

        Assert.Same(D.MovingPatternSourceNotOwner, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["b", "a borrowed lease"], Args(found));
    }

    [Fact]
    public void AMovingTuplePatternOnAFieldNamesTheField()
    {
        var pattern = PatternFragments.Tuple(r.Gauge, null, true);
        var found = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Move, gRef), Holder: Holder.Owner), r.View(), new FlowStep(FlowStepKind.Run, pattern));

        Assert.Same(D.MovingPatternSourceNotOwner, found.Descriptor);
        Assert.Equal(["g.Inner", "a field"], Args(found));
    }

    [Fact]
    public void TwoUsesOfOneCallAfterAMoveAreUseAfterMoveAtTheLaterNamingTheEarlier()
    {
        var later = Ref(g, 21);
        var found = Single(Beside(Use(new Place(g), UseAction.Borrow, later), Use(new Place(g), UseAction.Move, gRef)), r.View());

        Assert.Same(D.UseAfterMove, found.Descriptor);
        Assert.Same(later.Node, found.At);
        Assert.Equal(["g", "moved"], Args(found));
    }

    [Fact]
    public void AMoveBesideAnEarlierGrantIsALeaseViolationWithTheEarlierStandingForTheGrant()
    {
        var later = Ref(g, 21);
        var found = Single(Beside(Use(new Place(g), UseAction.Move, later), Use(new Place(g), UseAction.Freeze, gRef)), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(later.Node, found.At);
        Assert.Equal(["g", "move", "frozen"], Args(found));
    }

    [Fact]
    public void ALaterMoveBesideAnEarlierStoreIsUseAfterMoveOfWhatTheLaterMoves()
    {
        var found = Single(Beside(Use(new Place(g), UseAction.Move, Ref(g, 21)), Use(Under(g, r.Inner), UseAction.Replace, gRef)), r.View());

        Assert.Equal(["g", "moved"], Args(found));
    }

    [Fact]
    public void ALaterGrantBesideAnEarlierStoreIsALeaseViolationOfTheStore()
    {
        var found = Single(Beside(Use(new Place(g), UseAction.Borrow, Ref(g, 21)), Use(Under(g, r.Inner), UseAction.Replace, gRef)), r.View());

        Assert.Equal(["g.Inner", "replace", "borrowed"], Args(found));
    }

    [Fact]
    public void AnOwnedValueSharedIsMist0486WhoseDestinationNoFindingCarries()
    {
        Pinned(() => Single(new RowRefusal(RowReason.Shared, gRef), r.View()), nameof(D.OwnedValueInNonOwningField));
    }

    [Fact]
    public void ALocalCapturedByALambdaIsCapturedBindingAtTheLambda()
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(30), [], gRef, null, false, r.Gauge);
        var found = Single(new RowRefusal(RowReason.Captured, lambda, g), r.View(lambda));

        Assert.Same(D.CapturedBinding, found.Descriptor);
        Assert.Same(lambda.Node, found.At);
        Assert.Equal(["owned", "g", "lambda"], Args(found)[..3]);
    }

    [Fact]
    public void ThisUsedInsideAnAsyncOperandIsCapturedBindingNamingTheAsyncOperand()
    {
        var self = new ThisExpression(HandBuiltModel.Node(31), r.Gauge);
        var lifted = new AsyncExpression(HandBuiltModel.Node(32), self, r.Gauge, true);
        var found = Single(new RowRefusal(RowReason.Captured, self, BodyView.ThisRoot), r.View(lifted));

        Assert.Same(self.Node, found.At);
        Assert.Equal(["borrowed", "this", "async operand"], Args(found)[..3]);
    }

    [Fact]
    public void AContextValueReadByAnAsyncBlockIsCapturedBindingNamingTheContextType()
    {
        var block = new AsyncBlockExpression(HandBuiltModel.Node(33), HandBuiltModel.Block(), r.Gauge, false);
        var found = Single(new RowRefusal(RowReason.Captured, block, r.Gauge), r.View(block));

        Assert.Equal(["context", "Gauge", "async block"], Args(found)[..3]);
    }

    [Fact]
    public void ACaptureThatNamesNoSubjectCannotBeReported()
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(30), [], gRef, null, false, r.Gauge);

        Pinned(() => Single(new RowRefusal(RowReason.Captured, gRef), r.View(lambda)), nameof(D.CapturedBinding));
    }

    [Fact]
    public void ASlotBorrowOfNoOwningSlotIsNotAnOwningSlotWhoseReasonNoFindingCarries()
    {
        Pinned(() => Single(new RowRefusal(RowReason.NotAnOwningSlot, gRef), r.View()), nameof(D.NotAnOwningSlot));
    }

    [Fact]
    public void ABareRefToAnOwnedLocationIsOwnedPassedByRefWhoseParameterNoFindingCarries()
    {
        Pinned(() => Single(new RowRefusal(RowReason.PassedByRef, gRef), r.View()), nameof(D.OwnedPassedByRef));
    }

    [Fact]
    public void AnOwnedMemberBoundByAPatternIsOwnedMemberBoundByPatternAtThePattern()
    {
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"));
        var found = Single(new RowRefusal(RowReason.MemberBoundByPattern, pattern, r.Inner), r.View());

        Assert.Same(D.OwnedMemberBoundByPattern, found.Descriptor);
        Assert.Same(pattern.Node, found.At);
        Assert.Equal(["n", "(none)"], Args(found)[..2]);
        Assert.Contains("':='", Args(found)[2], StringComparison.Ordinal);
    }

    [Fact]
    public void TheDotNetBoundaryReasonsNameAMemberNoFindingCarries()
    {
        Pinned(() => Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, gRef), r.View()), nameof(D.ClrMemberOnOwnedValue));
        Pinned(() => Single(new RowRefusal(RowReason.ObligationPassedToClr, gRef), r.View()), nameof(D.ObligationPassedToClr));
        Pinned(() => Single(new RowRefusal(RowReason.ClrResultUnproven, gRef), r.View()), nameof(D.ClrResultUnproven));
    }

    [Fact]
    public void APendingTaskThatEscapesNamesALenderNoFindingCarries()
    {
        Pinned(() => Single(new RowRefusal(RowReason.PendingTaskEscapes, gRef), r.View()), nameof(D.PendingTaskEscapes));
    }

    [Fact]
    public void ALeaseOfAValueNothingOwnsNamesALocalNoFindingCarries()
    {
        Pinned(() => Single(new RowRefusal(RowReason.LeaseOfUnownedValue, gRef), r.View()), nameof(D.LeaseOfUnownedValue));
    }

    [Fact]
    public void AnAssignmentToALeaseNameIsALeaseViolationNamingItsTier()
    {
        var b = r.Local("b", Holder.Borrowed);
        var target = Ref(b, 40);
        var found = Single(new RowRefusal(RowReason.LeaseNameAssigned, target), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(target.Node, found.At);
        Assert.Equal(["b", "assign", "borrowed"], Args(found));
    }

    [Fact]
    public void AnAssignmentToThisHeldAsALeaseNamesThisAndItsLevel()
    {
        r.This = Holder.Frozen;
        var found = Single(new RowRefusal(RowReason.LeaseNameAssigned, new ThisExpression(HandBuiltModel.Node(41), r.Gauge)), r.View());

        Assert.Equal(["this", "assign", "frozen"], Args(found));
    }

    [Fact]
    public void EveryRowReasonHasAnArm()
    {
        foreach(var reason in Enum.GetValues<RowReason>())
        {
            try
            {
                _ = OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, gRef), new StepRefusals([], [new RowRefusal(reason, gRef)]), r.View()).ToList();
            }
            catch(NotSupportedException)
            {
            }
        }
    }

    [Fact]
    public void ThisIsSpelledThis()
    {
        Assert.Equal("this", Args(Single(new Refusal(Use(BodyView.ThisPlace, UseAction.Read, gRef), Moved: BodyView.ThisPlace), r.View()))[0]);
    }

    [Fact]
    public void AFieldPathIsSpelledWithDots()
    {
        var place = Under(BodyView.ThisRoot, r.Inner, r.V);

        Assert.Equal("this.Inner.V", Args(Single(new Refusal(Use(place, UseAction.Read, gRef), Moved: place), r.View()))[0]);
    }

    [Fact]
    public void ATupleElementIsSpelledAsMistNamesItsPosition()
    {
        var place = Under(g, 1);

        Assert.Equal("g.Item2", Args(Single(new Refusal(Use(place, UseAction.Read, gRef), Moved: place), r.View()))[0]);
    }

    [Fact]
    public void AMemberProjectedOutOfASpreadIsSpelledAsItsProjection()
    {
        var place = Under(BodyView.ThisRoot, r.Shapes, 1);

        Assert.Equal("this.Shapes2", Args(Single(new Refusal(Use(place, UseAction.Read, gRef), Moved: place), r.View()))[0]);
    }

    [Fact]
    public void ATemporaryAndAFieldOfOneAreSpelledAsTheValueOfTheExpression()
    {
        var made = new Place(gRef);
        var inner = Under(gRef, r.Inner);

        Assert.Equal("the value of this expression", Args(Single(new Refusal(Use(made, UseAction.Read, gRef), Moved: made), r.View()))[0]);
        Assert.Equal("'Inner' of the value of this expression", Args(Single(new Refusal(Use(inner, UseAction.Read, gRef), Moved: inner), r.View()))[0]);
    }

    [Fact]
    public void AContextValueHeldUnderNoNameIsSpelledByItsType()
    {
        var place = new Place(new Installed(r.Gauge, Holder.Frozen));

        Assert.Equal("the context value of 'Gauge'", Args(Single(new Refusal(Use(place, UseAction.Read, gRef), Moved: place), r.View()))[0]);
    }

    [Fact]
    public void AnEndOfALocalRefusedByAGrantIsReportedAtItsDeclaration()
    {
        var a = r.Local("a", declaredAt: 50);
        var declaration = new LocalDeclarationStatement(a, null);
        var grant = new Grant(new Place(a), Holder.Frozen, a, gRef);
        var found = Single(new Refusal(Use(new Place(a), UseAction.End, declaration), Lent: grant), r.View(), new FlowStep(FlowStepKind.Leave, HandBuiltModel.Block(declaration)));

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(a.DeclarationNode, found.At);
        Assert.Equal(["a", "end", "frozen"], Args(found));
    }

    [Fact]
    public void AnEndOfAParameterIsReportedAtTheParameter()
    {
        var parameter = new Parameter("p", r.Gauge) { DeclarationNode = DeclarationFragments.At<ParameterNode>(51) };
        var p = new LocalVariable("p", r.Gauge) { Parameter = parameter };
        var grant = new Grant(new Place(p), Holder.Borrowed, p, gRef);
        var found = Single(new Refusal(Use(new Place(p), UseAction.End, p), Lent: grant), r.View());

        Assert.Same(parameter.DeclarationNode, found.At);
    }

    [Fact]
    public void AnEndOfAPatternNameIsReportedAtItsPattern()
    {
        var n = r.Local("n");
        var pattern = PatternFragments.Test(r.Gauge, n);
        var grant = new Grant(new Place(n), Holder.Borrowed, n, gRef);
        var found = Single(new Refusal(Use(new Place(n), UseAction.End, pattern), Lent: grant), r.View());

        Assert.Same(pattern.Node, found.At);
    }

    [Fact]
    public void AnEndAtAWithExitIsReportedAtTheBindingInTheWithClause()
    {
        var c = r.Local("c", Holder.Borrowed, declaredAt: 52);
        var named = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), c);
        var bare = new WithBlockStatement(Ref(g, 53), HandBuiltModel.Block());
        var held = new Place(new Installed(bare, Holder.Borrowed));

        var atBinding = Single(new Refusal(Use(new Place(c), UseAction.End, named, role: UseRole.Installed), Lent: new Grant(new Place(c), Holder.Frozen, named, gRef)), r.View(named));
        var atValue = Single(new Refusal(Use(held, UseAction.End, bare, role: UseRole.Installed), Lent: new Grant(held, Holder.Frozen, bare, gRef)), r.View());

        Assert.Same(c.DeclarationNode, atBinding.At);
        Assert.Same(bare.Value.Node, atValue.At);
    }

    [Fact]
    public void ATemporaryThatEndsWhileLentIsReportedAtTheExpressionThatYieldsIt()
    {
        var made = new Place(gRef);
        var grant = new Grant(made, Holder.Borrowed, g, gRef);
        var found = Single(new Refusal(Use(made, UseAction.End, gRef), Lent: grant), r.View(), new FlowStep(FlowStepKind.End, new ExpressionStatement(gRef)));

        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["the value of this expression", "end", "borrowed"], Args(found));
    }

    [Fact]
    public void ANodeWithNoSyntaxIsReportedAtThePatternThatHoldsIt()
    {
        var tuple = PatternFragments.Tuple(r.Gauge, null, false, PatternFragments.Test(r.Gauge));
        var element = new ListPatternElement(null, false, r.Gauge);
        var list = new ListPattern(HandBuiltModel.Node(60), [element], r.Gauge);
        var place = Under(g, r.Inner);

        var atTuple = Single(new Refusal(Use(place, UseAction.Read, new TupleElement(tuple, 0)), Moved: new Place(g)), r.View());
        var atList = Single(new Refusal(Use(place, UseAction.Read, element), Moved: new Place(g)), r.View(list));

        Assert.Same(tuple.Node, atTuple.At);
        Assert.Same(list.Node, atList.At);
    }

    [Fact]
    public void TheSameFindingTwiceIsOneDiagnostic()
    {
        var refusal = new Refusal(Use(new Place(g), UseAction.Read, gRef), Moved: new Place(g));
        var step = new FlowStep(FlowStepKind.Evaluate, gRef);
        var twice = OwnershipReports.Of(step, new StepRefusals([refusal, refusal], []), r.View()).ToList();

        _ = Assert.Single(twice);
        _ = Assert.Single(OwnershipReports.Once([.. twice, .. OwnershipReports.Of(step, new StepRefusals([refusal], []), r.View())]));
    }

    [Fact]
    public void NoTierFitsIsReportedAtTheUseThatRefusedTheLocalUnderReadonlyRef()
    {
        var v = r.Local("v", Holder.ReadonlyRef);
        var at = Ref(v, 70);
        var found = Assert.Single(OwnershipReports.NoTierFits(v, new Refusal(Use(new Place(v), UseAction.Move, at, Holder.ReadonlyRef), Holder: Holder.ReadonlyRef), r.View()));

        Assert.Same(D.NoTierFits, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["v", "this use would move it, which readonly ref does not allow"], Args(found));
    }
}