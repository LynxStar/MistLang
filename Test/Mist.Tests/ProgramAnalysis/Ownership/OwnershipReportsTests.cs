using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    private static void Unreported(Action report, string closest)
    {
        var missing = Assert.Throws<NotSupportedException>(report);

        Assert.Contains("no descriptor in the catalogue", missing.Message, StringComparison.Ordinal);
        Assert.Contains(closest, missing.Message, StringComparison.Ordinal);
    }

    private Method Member(string name, params Parameter[] parameters)
    {
        return new Method(name, r.Gauge, [.. parameters], default);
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
    public void AReceiverRefusedByItsHoldersTierIsThisTierMismatchNamingTheMemberAndTheLevelItNeeds()
    {
        var f = r.Local("f", Holder.Frozen);
        var at = Ref(f, 5);
        var found = Single(new Refusal(Use(new Place(f), UseAction.Borrow, at, Holder.Frozen, UseRole.Receiver, Member("Tune")), Holder: Holder.Frozen), r.View());

        Assert.Same(D.ThisTierMismatch, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["Tune", "borrowed", "f", "frozen"], Args(found));
        Pinned(() => Single(new Refusal(Use(new Place(f), UseAction.Borrow, at, Holder.Frozen, UseRole.Receiver), Holder: Holder.Frozen), r.View()), nameof(D.ThisTierMismatch));
    }

    [Fact]
    public void AReceiverThatWouldConsumeAnInstalledValueIsStillThisTierMismatch()
    {
        var c = r.Local("c", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), c);
        r.Declares(scope, c);
        var found = Single(new Refusal(Use(new Place(c), UseAction.Move, scope.Value, Holder.Borrowed, UseRole.Receiver, Member("Drop")), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.ThisTierMismatch, found.Descriptor);
        Assert.Equal(["Drop", "owned", "c", "borrowed"], Args(found));
    }

    [Fact]
    public void AConsumingCallOnAFieldOrOnABorrowedRefNameIsMoveOutOfOwningSlotAsRequirement9Point1Asks()
    {
        var p = r.Local("p", Holder.BorrowedRef);
        var onField = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Move, gRef, Holder.Owner, UseRole.Receiver, Member("Consume")), Holder: Holder.Owner), r.View());
        var onLent = Single(new Refusal(Use(new Place(p), UseAction.Move, Ref(p), Holder.BorrowedRef, UseRole.Receiver, Member("Consume")), Holder: Holder.BorrowedRef), r.View());

        Assert.Same(D.MoveOutOfOwningSlot, onField.Descriptor);
        Assert.Same(gRef.Node, onField.At);
        Assert.Equal(["move", "g.Inner"], Args(onField)[..2]);
        Assert.Contains("'=:'", Args(onField)[2], StringComparison.Ordinal);
        Assert.Same(D.MoveOutOfOwningSlot, onLent.Descriptor);
        Assert.Equal(["move", "p"], Args(onLent)[..2]);
    }

    [Fact]
    public void AUseNoHolderAllowsAtItsDepthHasNoLevelItNeeds()
    {
        var lent = Use(Under(g, r.Inner), UseAction.End, gRef, Holder.Borrowed, made: new Parameter("p", r.Gauge));

        _ = Assert.Throws<ArgumentException>(() => Single(new Refusal(lent, Holder: Holder.Borrowed), r.View()));
    }

    [Fact]
    public void AnOperandLentBelowWhatItsParameterNeedsIsIncompatibleLendNamingTheParameter()
    {
        var f = r.Local("f", Holder.Frozen);
        var at = Ref(f, 6);
        var found = Single(new Refusal(Use(new Place(f), UseAction.Borrow, at, Holder.Frozen, made: new Parameter("p", r.Gauge)), Holder: Holder.Frozen), r.View());

        Assert.Same(D.IncompatibleLend, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["frozen", "'f'", "borrowed", "p"], Args(found));
        Pinned(() => Single(new Refusal(Use(new Place(f), UseAction.Borrow, at, Holder.Frozen), Holder: Holder.Frozen), r.View()), nameof(D.IncompatibleLend));
    }

    [Fact]
    public void AUseOfThisItsWrittenLevelDoesNotAllowIsThisTierInsufficientWhoseMemberNoFindingCarries()
    {
        var self = new ThisExpression(HandBuiltModel.Node(9), r.Gauge);

        Pinned(() => Single(new Refusal(Use(BodyView.ThisPlace, UseAction.Borrow, self, Holder.Frozen, made: new Parameter("p", r.Gauge)), Holder: Holder.Frozen), r.View()), nameof(D.ThisTierInsufficient));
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
    public void AMoveFromALeaseNameIsLentReferenceEscapesNamingWhereItWouldGo()
    {
        var b = r.Local("b", Holder.Borrowed);
        var passed = Ref(b, 14);
        var returned = Ref(b, 15);
        var kept = Ref(b, 16);
        r.Takes(new ReturnStatement(returned, r.Gauge), returned);
        r.Takes(HandBuiltModel.Block(), kept);
        var found = Single(new Refusal(Use(new Place(b), UseAction.Move, passed, Holder.Borrowed, made: new Parameter("sink", r.Gauge)), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.LentReferenceEscapes, found.Descriptor);
        Assert.Same(passed.Node, found.At);
        Assert.Equal(["pass", "borrowed", "b", "to parameter 'sink'"], Args(found));
        Assert.Equal(["return", "borrowed", "b", "from this member"], Args(Single(new Refusal(Use(new Place(b), UseAction.Move, returned, Holder.Borrowed), Holder: Holder.Borrowed), r.View())));
        Pinned(() => Single(new Refusal(Use(new Place(b), UseAction.Move, kept, Holder.Borrowed), Holder: Holder.Borrowed), r.View()), nameof(D.LentReferenceEscapes));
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

    [Theory]
    [InlineData(nameof(UseAction.Move), "move")]
    [InlineData(nameof(UseAction.Replace), "replace")]
    [InlineData(nameof(UseAction.Exchange), "exchange")]
    public void AConsumingUseThroughTheBindingOfAWithScopeIsInstalledValueConsumed(string action, string verb)
    {
        var c = r.Local("c", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), c);
        var at = Ref(c, 11);
        r.Declares(scope, c);
        var found = Single(new Refusal(Use(new Place(c), Enum.Parse<UseAction>(action), at, Holder.Borrowed), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.InstalledValueConsumed, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal([verb, "c"], Args(found));
    }

    [Fact]
    public void AnEndOfTheBindingOfAWithScopeIsInstalledValueConsumedAtTheValueTheScopeInstalls()
    {
        var c = r.Local("c", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g, 12), HandBuiltModel.Block(), c);
        r.Declares(scope, c);
        var found = Single(new Refusal(Use(new Place(c), UseAction.End, Ref(c, 11), Holder.Borrowed), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.InstalledValueConsumed, found.Descriptor);
        Assert.Same(scope.Value.Node, found.At);
        Assert.Equal(["end", "c"], Args(found));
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
    public void AChangingContextReadUnderAFrozenInstallationIsNotInstalledValueConsumedAndHasNoDescriptor()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Frozen);
        var read = new ReadThrough(r.Gauge, Member("Tune"));

        Unreported(() => Single(new Refusal(Use(new Place(installed), UseAction.Borrow, gRef, Holder.Frozen, UseRole.Installed, read), Holder: Holder.Frozen), r.View()), nameof(D.IncompatibleLend));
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
    public void AMovingPatternOnAnInstalledValueNamesItsKind()
    {
        var c = r.Local("c", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), c);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"), moves: true);
        r.Declares(scope, c);
        var found = Single(new Refusal(Use(new Place(c), UseAction.Move, Ref(c, 13), Holder.Borrowed), Holder: Holder.Borrowed), r.View(), new FlowStep(FlowStepKind.Run, pattern));

        Assert.Same(D.MovingPatternSourceNotOwner, found.Descriptor);
        Assert.Equal(["c", "an installed value"], Args(found));
    }

    [Fact]
    public void AMovingTuplePatternOnAFieldIsMoveOutOfOwningSlotAsRequirement9Point1Asks()
    {
        var pattern = PatternFragments.Tuple(r.Gauge, null, true);
        var found = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Move, gRef), Holder: Holder.Owner), r.View(), new FlowStep(FlowStepKind.Run, pattern));

        Assert.Same(D.MoveOutOfOwningSlot, found.Descriptor);
        Assert.Equal(["move", "g.Inner"], Args(found)[..2]);
        Assert.Contains("'=:'", Args(found)[2], StringComparison.Ordinal);
    }

    [Fact]
    public void AMovingPatternOnABorrowedRefParameterIsMoveOutOfOwningSlot()
    {
        var p = r.Local("p", Holder.BorrowedRef);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"), moves: true);
        var found = Single(new Refusal(Use(new Place(p), UseAction.Move, Ref(p), Holder.BorrowedRef), Holder: Holder.BorrowedRef), r.View(), new FlowStep(FlowStepKind.Run, pattern));

        Assert.Same(D.MoveOutOfOwningSlot, found.Descriptor);
        Assert.Equal(["move", "p"], Args(found)[..2]);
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
    public void AUseBesideAnEarlierMoveOfAFieldNamesTheFieldMoved()
    {
        var found = Single(Beside(Use(new Place(g), UseAction.Read, Ref(g, 21)), Use(Under(g, r.Inner), UseAction.Move, gRef)), r.View());

        Assert.Equal(["g.Inner", "moved"], Args(found));
    }

    [Fact]
    public void AMoveOfAFieldBesideAnEarlierGrantNamesTheFieldTheLaterMoves()
    {
        var found = Single(Beside(Use(Under(g, r.Inner), UseAction.Move, Ref(g, 21)), Use(new Place(g), UseAction.Freeze, gRef)), r.View());

        Assert.Equal(["g.Inner", "move", "frozen"], Args(found));
    }

    [Fact]
    public void AUseOfAFieldRefusedByAGrantOfItsHolderNamesTheFieldUsed()
    {
        var found = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Move, gRef), Lent: new Grant(new Place(g), Holder.Borrowed, g, gRef)), r.View());

        Assert.Equal(["g.Inner", "move", "borrowed"], Args(found));
    }

    [Fact]
    public void AContextReadRefusedByAGrantOrAMoveHasNoDescriptorThatNamesItsContextTypeAndMember()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var scope = new WithBlockStatement(Ref(g), HandBuiltModel.Block(), conn);
        var read = new Use(new Place(conn), Holder.Borrowed, UseAction.Borrow, gRef, Role: UseRole.Installed, For: new ReadThrough(r.Gauge, Member("Tune")));
        r.Declares(scope, conn);

        Unreported(() => Single(new Refusal(read, Lent: new Grant(new Place(conn), Holder.Frozen, g, gRef)), r.View()), nameof(D.LeaseViolation));
        Unreported(() => Single(new Refusal(read, Moved: new Place(conn)), r.View()), nameof(D.UseAfterMove));
    }

    [Fact]
    public void AContextReadRefusedBesideAnotherUseOfItsCallHasNoDescriptorThatNamesItsContextTypeAndMember()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var read = new Use(new Place(conn), Holder.Borrowed, UseAction.Borrow, gRef, Role: UseRole.Installed, For: new ReadThrough(r.Gauge, Member("Bump")));
        var passed = Use(new Place(conn), UseAction.Borrow, gRef, Holder.Borrowed, made: new Parameter("c", r.Gauge));

        Unreported(() => Single(Beside(read, passed), r.View()), nameof(D.LeaseViolation));
        Unreported(() => Single(Beside(passed, read), r.View()), nameof(D.LeaseViolation));
        Unreported(() => Single(Beside(read, passed with { Action = UseAction.Move }), r.View()), nameof(D.UseAfterMove));
    }

    [Fact]
    public void AnInstallationRefusedByAGrantIsALeaseViolationOfTheValueItInstalls()
    {
        var installing = new Use(new Place(g), Holder.Owner, UseAction.Freeze, gRef, Role: UseRole.Installed);
        var found = Single(new Refusal(installing, Lent: new Grant(new Place(g), Holder.Borrowed, g, gRef)), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Equal(["g", "freeze", "borrowed"], Args(found));
    }

    [Fact]
    public void AnOwnedValueSharedWithAFieldIsMist0486NamingTheField()
    {
        var field = new Field("Kept", r.Gauge, OwnershipKind.Unrestricted, default);
        var found = Single(new RowRefusal(RowReason.Shared, gRef, field), r.View());

        Assert.Same(D.OwnedValueInNonOwningField, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["g", "Kept"], Args(found));
    }

    [Fact]
    public void AnOwnedValueSharedWithADestinationThatIsNoFieldHasNoDescriptor()
    {
        Unreported(() => Single(new RowRefusal(RowReason.Shared, gRef, new Parameter("p", r.Gauge)), r.View()), nameof(D.OwnedValueInNonOwningField));
        Unreported(() => Single(new RowRefusal(RowReason.Shared, gRef, r.Local("x")), r.View()), nameof(D.OwnedValueInNonOwningField));
    }

    [Fact]
    public void ALocalCapturedByALambdaIsCapturedBindingAtTheLambda()
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(30), [], gRef, null, false, r.Gauge);
        var found = Single(new RowRefusal(RowReason.Captured, lambda, g), r.View());

        Assert.Same(D.CapturedBinding, found.Descriptor);
        Assert.Same(lambda.Node, found.At);
        Assert.Equal(["owned", "g", "lambda"], Args(found)[..3]);
    }

    [Fact]
    public void ACapturedLeaseNamesItsOwnTier()
    {
        var b = r.Local("b", Holder.Borrowed);
        var lambda = new LambdaExpression(HandBuiltModel.Node(30), [], Ref(b), null, false, r.Gauge);
        var found = Single(new RowRefusal(RowReason.Captured, lambda, b), r.View());

        Assert.Equal(["borrowed", "b", "lambda"], Args(found)[..3]);
    }

    [Fact]
    public void AnInstalledValueCapturedByAnAsyncOperandNamesTheInstallationAndItsTier()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Frozen);
        var lifted = new AsyncExpression(HandBuiltModel.Node(32), gRef, r.Gauge, true);
        var found = Single(new RowRefusal(RowReason.Captured, lifted, installed), r.View());

        Assert.Equal(["frozen", "the value this 'with' installs", "async operand"], Args(found)[..3]);
    }

    [Fact]
    public void ALocalCapturedByALocalFunctionIsCapturedBindingAtTheFunction()
    {
        var function = new Method("Local", r.Gauge, [], default) { DeclarationNode = HandBuiltModel.Node(80) };
        var statement = new LocalFunctionStatement(function, []);
        var found = Single(new RowRefusal(RowReason.Captured, statement, g), r.View());

        Assert.Same(D.CapturedBinding, found.Descriptor);
        Assert.Same(function.DeclarationNode, found.At);
        Assert.Equal(["owned", "g", "local function"], Args(found)[..3]);
    }

    [Fact]
    public void ThisCapturedByAFunctionValueIsCapturedBindingNamingTheFunctionValue()
    {
        var method = new Method("Run", r.Gauge, [], default);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(81), null, method, r.Gauge);
        var found = Single(new RowRefusal(RowReason.Captured, reference, BodyView.ThisRoot), r.View());

        Assert.Same(reference.Node, found.At);
        Assert.Equal(["borrowed", "this", "function value"], Args(found)[..3]);
    }

    [Fact]
    public void ThisUsedInsideAnAsyncOperandIsCapturedBindingNamingTheAsyncOperand()
    {
        var self = new ThisExpression(HandBuiltModel.Node(31), r.Gauge);
        var lifted = new AsyncExpression(HandBuiltModel.Node(32), self, r.Gauge, true);
        r.Takes(lifted, self);
        var found = Single(new RowRefusal(RowReason.Captured, self, BodyView.ThisRoot), r.View());

        Assert.Same(self.Node, found.At);
        Assert.Equal(["borrowed", "this", "async operand"], Args(found)[..3]);
    }

    [Fact]
    public void AContextValueReadByAnAsyncBlockIsCapturedBindingNamingTheContextType()
    {
        var block = new AsyncBlockExpression(HandBuiltModel.Node(33), HandBuiltModel.Block(), r.Gauge, false);
        var found = Single(new RowRefusal(RowReason.Captured, block, r.Gauge), r.View());

        Assert.Equal(["context", "Gauge", "async block"], Args(found)[..3]);
    }

    [Fact]
    public void ACaptureThatNamesNoSubjectCannotBeReported()
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(30), [], gRef, null, false, r.Gauge);

        r.Takes(lambda, gRef);

        Pinned(() => Single(new RowRefusal(RowReason.Captured, gRef), r.View()), nameof(D.CapturedBinding));
    }

    [Fact]
    public void ASlotBorrowOfThisOrOfATemporaryIsNotAnOwningSlotSayingWhy()
    {
        var self = new ThisExpression(HandBuiltModel.Node(17), r.Gauge);
        var made = HandBuiltModel.Literal(r.Gauge, 1L);
        var swap = new Parameter("slot", r.Gauge);
        var found = Single(new RowRefusal(RowReason.NotAnOwningSlot, self, swap), r.View());

        Assert.Same(D.NotAnOwningSlot, found.Descriptor);
        Assert.Same(self.Node, found.At);
        Assert.Equal(["lend the slot of", "this", "'this' is no location of the member"], Args(found));
        Assert.Equal(["lend the slot of", "the value of this expression", "a temporary is held in no location"], Args(Single(new RowRefusal(RowReason.NotAnOwningSlot, made, swap), r.View())));
    }

    [Fact]
    public void ABareRefToAnOwnedLocationIsOwnedPassedByRefNamingTheParameter()
    {
        var engine = r.Local("engine", type: r.Engine);
        var at = Ref(engine, 18);
        var found = Single(new RowRefusal(RowReason.PassedByRef, at, new Parameter("p", r.Engine)), r.View());

        Assert.Same(D.OwnedPassedByRef, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["owned binding", "engine", "p"], Args(found));
        Unreported(() => Single(new RowRefusal(RowReason.PassedByRef, at, engine), r.View()), nameof(D.OwnedPassedByRef));
        Unreported(() => Single(new RowRefusal(RowReason.PassedByRef, gRef, new Parameter("p", r.Gauge)), r.View()), nameof(D.OwnedPassedByRef));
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
    public void ADotNetMemberOnAnOwnedValueNamesTheMemberAndTheValue()
    {
        var found = Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, gRef, Member("ToText")), r.View());

        Assert.Same(D.ClrMemberOnOwnedValue, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["ToText", "'g'", "Gauge"], Args(found)[..3]);
        Pinned(() => Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, gRef), r.View()), nameof(D.ClrMemberOnOwnedValue));
    }

    [Fact]
    public void AnObligationPassedToDotNetNamesTheMemberAndTheParameter()
    {
        var k = r.Local("k", type: r.Ticket);
        var at = Ref(k, 19);
        var found = Single(new RowRefusal(RowReason.ObligationPassedToClr, at, new Passed(Member("Sink"), new Parameter("p", r.Ticket))), r.View());

        Assert.Same(D.ObligationPassedToClr, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["'k'", "linear", "Ticket", "p", "Sink"], Args(found));
        Pinned(() => Single(new RowRefusal(RowReason.ObligationPassedToClr, at), r.View()), nameof(D.ObligationPassedToClr));
    }

    [Fact]
    public void AnOwnedResultOfDotNetNamesTheMemberAndTheTypeTheCallYields()
    {
        var make = new Method("Make", r.Engine, [], default);
        var loop = HandBuiltModel.Block();
        var found = Single(new RowRefusal(RowReason.ClrResultUnproven, gRef, make), r.View());

        Assert.Same(D.ClrResultUnproven, found.Descriptor);
        Assert.Equal(["Make", "Gauge"], Args(found));
        Assert.Equal(["Make", "Engine"], Args(Single(new RowRefusal(RowReason.ClrResultUnproven, loop, make), r.View())));
        Pinned(() => Single(new RowRefusal(RowReason.ClrResultUnproven, gRef), r.View()), nameof(D.ClrResultUnproven));
    }

    [Fact]
    public void APendingTaskThatEscapesNamesWhatTakesItAndItsLender()
    {
        var t = r.Local("t");
        var passed = Ref(t, 20);
        var lambda = new LambdaExpression(HandBuiltModel.Node(21), [], gRef, null, false, r.Gauge);
        var context = new Lending(new Place(new Installed(r.Engine, Holder.Frozen)), new ReadThrough(r.Engine, Member("Fetch")));
        r.Takes(UsesFragments.Call(Member("Keep", new Parameter("task", r.Gauge)), null, passed), passed);
        var found = Single(new RowRefusal(RowReason.PendingTaskEscapes, passed, new Lending(new Place(g), null)), r.View());

        Assert.Same(D.PendingTaskEscapes, found.Descriptor);
        Assert.Same(passed.Node, found.At);
        Assert.Equal(["pass", "task 't'", "g", "(none)"], Args(found));
        Assert.Equal(["capture", "a task it captures", "Engine", "The call reads 'Engine' from context through 'Fetch'"], Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, lambda, context), r.View())));
        Pinned(() => Single(new RowRefusal(RowReason.PendingTaskEscapes, gRef), r.View()), nameof(D.PendingTaskEscapes));
    }

    [Fact]
    public void ATaskOfAContextReadReturnedThroughAnAsyncOperandNamesTheReturnTheContextTypeAndTheMember()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var fetch = Member("Fetch");
        var call = UsesFragments.Call(fetch, null);
        var kept = new AsyncExpression(HandBuiltModel.Node(22), call, r.Gauge, false);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(23), HandBuiltModel.Block(), r.Gauge, false);
        r.Takes(kept, call);
        r.Takes(new ReturnStatement(kept, r.Gauge), kept);
        r.Declares(new WithBlockStatement(gRef, HandBuiltModel.Block(), conn), conn);
        var read = new ReadThrough(r.Engine, fetch);

        Assert.Equal(["return", "this task", "conn", "The call reads 'Engine' from context through 'Fetch'"], Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, call, new Lending(new Place(conn), read)), r.View())));
        Assert.Equal("The async block reads 'Engine' from context", Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, block, new Lending(new Place(conn), read with { Member = block })), r.View()))[3]);
        Pinned(() => Single(new RowRefusal(RowReason.PendingTaskEscapes, call, new Lending(new Place(conn), read with { Member = null })), r.View()), nameof(D.PendingTaskEscapes));
    }

    [Fact]
    public void ALeaseOfAValueNothingOwnsNamesTheLocalAndItsTier()
    {
        var b = r.Local("b", Holder.Borrowed);
        var found = Single(new RowRefusal(RowReason.LeaseOfUnownedValue, gRef, b), r.View());

        Assert.Same(D.LeaseOfUnownedValue, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["borrowed", "b", "the value of this expression"], Args(found));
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
    public void WhatAUseIsMadeForTakesNoPartInItsEquality()
    {
        var plain = Use(new Place(g), UseAction.Borrow, gRef);
        var passed = Use(new Place(g), UseAction.Borrow, gRef, made: new Parameter("p", r.Gauge));

        Assert.Equal(plain, passed);
        Assert.Equal(plain.GetHashCode(), passed.GetHashCode());
        Assert.NotEqual(plain, plain with { Until = g });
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
    public void TheSameFindingAtTwoNodesIsTwoDiagnostics()
    {
        var other = Ref(g, 8);
        var found = OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, gRef), new StepRefusals([new Refusal(Use(new Place(g), UseAction.Read, gRef), Moved: new Place(g)), new Refusal(Use(new Place(g), UseAction.Read, other), Moved: new Place(g))], []), r.View()).ToList();

        Assert.Equal([gRef.Node, other.Node], found.Select(finding => finding.At));
    }

    [Fact]
    public void TwoFindingsAtOneNodeThatNameDifferentPlacesAreTwoDiagnostics()
    {
        var h = r.Local("h");
        var found = OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, gRef), new StepRefusals([new Refusal(Use(new Place(g), UseAction.Read, gRef), Moved: new Place(g)), new Refusal(Use(new Place(h), UseAction.Read, gRef), Moved: new Place(h))], []), r.View()).ToList();

        Assert.Equal(["g", "h"], found.Select(finding => Args(finding)[0]));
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