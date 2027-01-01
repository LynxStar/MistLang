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
    public void AReceiverThatWouldConsumeAnInstalledValueReportsTheInstallation()
    {
        var c = r.Local("c", Holder.Borrowed);
        var use = Use(new Place(c), UseAction.Move, Ref(c, 11), Holder.Borrowed, UseRole.Receiver, Member("Drop")) with { InstalledValue = true };
        var found = Single(new Refusal(use, Holder: Holder.Borrowed), r.View());

        Assert.Same(D.InstalledValueConsumed, found.Descriptor);
        Assert.Equal(["move", "c"], Args(found));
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
    }

    [Theory]
    [InlineData((int)Holder.Frozen, (int)UseAction.Write, "write to")]
    [InlineData((int)Holder.Frozen, (int)UseAction.Replace, "replace")]
    [InlineData((int)Holder.Frozen, (int)UseAction.Exchange, "exchange")]
    [InlineData((int)Holder.Frozen, (int)UseAction.SlotBorrow, "lend the slot of")]
    [InlineData((int)Holder.ReadonlyRef, (int)UseAction.Write, "write to")]
    [InlineData((int)Holder.ReadonlyRef, (int)UseAction.Replace, "replace")]
    [InlineData((int)Holder.ReadonlyRef, (int)UseAction.Exchange, "exchange")]
    [InlineData((int)Holder.ReadonlyRef, (int)UseAction.SlotBorrow, "lend the slot of")]
    public void AChangeThroughAReadingLeaseReportsTheActionAndHolder(int held, int operation, string verb)
    {
        var holder = (Holder)held;
        var action = (UseAction)operation;
        var local = r.Local("g", holder);
        var field = action == UseAction.Write ? r.V : r.Inner;
        var at = OwnedSlotFragments.Access(Ref(local), field);
        var found = Single(new Refusal(Use(Under(local, field), action, at, holder), Holder: holder), r.View());

        Assert.Same(D.WriteThroughReadingLease, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal([verb, $"g.{field.Name}", "'g'", holder == Holder.Frozen ? "frozen" : "readonly ref"], Args(found));
    }

    [Theory]
    [InlineData("frozen")]
    [InlineData("readonly ref")]
    public void AReplacementThroughAReadingLeaseIsReportedAtTheField(string tier)
    {
        var holder = tier == "frozen" ? Holder.Frozen : Holder.ReadonlyRef;
        var rack = r.Local("rack", holder);
        var at = OwnedSlotFragments.Access(Ref(rack), r.Inner);
        var use = Use(Under(rack, r.Inner), UseAction.Replace, at, holder);

        var found = Single(new Refusal(use, Holder: holder), r.View());

        Assert.Same(D.WriteThroughReadingLease, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Same(at, Assert.Single(found.About));
        Assert.Equal(["replace", "rack.Inner", "'rack'", tier], Args(found));
    }

    [Fact]
    public void AMoveFromALeaseNameIsLentReferenceEscapesNamingWhereItWouldGo()
    {
        var b = r.Local("b", Holder.Borrowed);
        var passed = Ref(b, 14);
        var returned = Ref(b, 15);
        var kept = Ref(b, 16);
        var found = Single(new Refusal(Use(new Place(b), UseAction.Move, passed, Holder.Borrowed, made: new Parameter("sink", r.Gauge)), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.LentReferenceEscapes, found.Descriptor);
        Assert.Same(passed.Node, found.At);
        Assert.Equal(["pass", "borrowed", "b", "to parameter 'sink'"], Args(found));
        var toReturn = Use(new Place(b), UseAction.Move, returned, Holder.Borrowed, made: new MoveDestination("return", "from this member"));
        var toResult = Use(new Place(b), UseAction.Move, kept, Holder.Borrowed, made: new MoveDestination("store", "in a result"));
        var returnedReport = Single(new Refusal(toReturn, Holder: Holder.Borrowed), r.View());
        var keptReport = Single(new Refusal(toResult, Holder: Holder.Borrowed), r.View());

        Assert.Equal("MIST0508", returnedReport.Descriptor.Number.Value);
        Assert.Equal("MIST0508", keptReport.Descriptor.Number.Value);
        Assert.Equal(["return", "borrowed", "b", "from this member"], Args(returnedReport));
        Assert.Equal(["store", "borrowed", "b", "in a result"], Args(keptReport));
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
        var at = Ref(c, 11);
        var use = Use(new Place(c), Enum.Parse<UseAction>(action), at, Holder.Borrowed) with { InstalledValue = true };
        var found = Single(new Refusal(use, Holder: Holder.Borrowed), r.View());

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
        var use = Use(new Place(c), UseAction.End, Ref(c, 11), Holder.Borrowed) with { InstalledValue = true };
        var found = Single(new Refusal(use, Holder: Holder.Borrowed), r.View());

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
        Assert.Equal(["move", "the value this with scope installs"], Args(found));
    }

    [Fact]
    public void ASlotBorrowOfAnInstalledValueIsInstalledValueConsumed()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Borrowed);
        var use = Use(new Place(installed), UseAction.SlotBorrow, gRef, Holder.Borrowed) with { InstalledValue = true };
        var found = Single(new Refusal(use, Holder: Holder.Borrowed), r.View());

        Assert.Equal(["lend the slot of", "the value this with scope installs"], Args(found));
    }

    [Fact]
    public void AChangingContextReadNamesItsConsumerAndTheInstalledValuesAccess()
    {
        var conn = r.Local("conn", Holder.Frozen);
        var read = new ReadThrough(r.Gauge, Member("Tune"));
        var use = Use(new Place(conn), UseAction.Borrow, gRef, Holder.Frozen, UseRole.Installed, read);
        var found = Single(new Refusal(use, Holder: Holder.Frozen), r.View());

        Assert.Equal("MIST0620", found.Descriptor.Number.Value);
        Assert.Equal(["Gauge", "'Tune'", "conn", "frozen", "borrowed"], Args(found));
    }

    [Fact]
    public void AnInstallationWithoutAParameterNamesItsAvailableAccess()
    {
        var installed = new Installed(new WithBlockStatement(Ref(g), HandBuiltModel.Block()), Holder.Frozen);
        var use = Use(new Place(installed), UseAction.Borrow, gRef, Holder.Frozen, UseRole.Installed);
        var found = Single(new Refusal(use, Holder: Holder.Frozen), r.View());

        Assert.Equal("MIST0616", found.Descriptor.Number.Value);
        Assert.Equal(["borrow", "the value this with scope installs", "frozen", "borrowed"], Args(found));
    }

    [Fact]
    public void AMovingPatternOnALeaseIsMovingPatternSourceNotOwner()
    {
        var b = r.Local("b", Holder.Borrowed);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"), moves: true);
        var at = Ref(b, 13);
        var found = Single(new Refusal(Use(new Place(b), UseAction.Move, at, Holder.Borrowed, made: new PatternMove(pattern)), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.MovingPatternSourceNotOwner, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["b", "a borrowed lease"], Args(found));
    }

    [Fact]
    public void AMovingPatternThatStoresALeaseASelectionYieldsIsLentReferenceEscapes()
    {
        var e = r.Local("e", Holder.Borrowed);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("g"), moves: true);
        var at = Ref(e, 13);
        var use = Use(new Place(e), UseAction.Move, at, Holder.Borrowed, made: new PatternMove(pattern, new MoveDestination("store", "in 'g'")));
        var found = Single(new Refusal(use, Holder: Holder.Borrowed), r.View());

        Assert.Same(D.LentReferenceEscapes, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["store", "borrowed", "e", "in 'g'"], Args(found));
    }

    [Fact]
    public void AMovingPatternOnAnInstalledValueNamesItsKind()
    {
        var c = r.Local("c", Holder.Borrowed);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"), moves: true);
        var use = Use(new Place(c), UseAction.Move, Ref(c, 13), Holder.Borrowed, made: new PatternMove(pattern)) with { InstalledValue = true };
        var found = Single(new Refusal(use, Holder: Holder.Borrowed), r.View());

        Assert.Same(D.MovingPatternSourceNotOwner, found.Descriptor);
        Assert.Equal(["c", "an installed value"], Args(found));
    }

    [Fact]
    public void AMovingTuplePatternOnAFieldIsMoveOutOfOwningSlotAsRequirement9Point1Asks()
    {
        var pattern = PatternFragments.Tuple(r.Gauge, null, true);
        var found = Single(new Refusal(Use(Under(g, r.Inner), UseAction.Move, gRef, made: new PatternMove(pattern)), Holder: Holder.Owner), r.View());

        Assert.Same(D.MoveOutOfOwningSlot, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["move", "g.Inner"], Args(found)[..2]);
        Assert.Contains("'=:'", Args(found)[2], StringComparison.Ordinal);
    }

    [Fact]
    public void AMovingPatternOnABorrowedRefParameterIsMoveOutOfOwningSlot()
    {
        var p = r.Local("p", Holder.BorrowedRef);
        var pattern = PatternFragments.Test(r.Gauge, r.Local("n"), moves: true);
        var found = Single(new Refusal(Use(new Place(p), UseAction.Move, Ref(p), Holder.BorrowedRef, made: new PatternMove(pattern)), Holder: Holder.BorrowedRef), r.View());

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
    public void AContextReadRefusedByAMoveReportsUseAfterMoveAtTheReadingCall()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var at = UsesFragments.Call(Member("Tune"), null);
        var read = Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, at.Method));
        var found = Single(new Refusal(read, Moved: new Place(conn), MovedAt: gRef), r.View());

        Assert.Equal("MIST0227", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Same(at, Assert.Single(found.About));
        Assert.Equal(["conn (Gauge from context through Tune)", "moved"], Args(found));
    }

    [Fact]
    public void AContextReadRefusedByAGrantReportsLeaseViolationAtTheReadingCall()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var at = UsesFragments.Call(Member("Tune"), null);
        var read = Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, at.Method));
        var found = Single(new Refusal(read, Lent: new Grant(new Place(conn), Holder.Frozen, g, gRef)), r.View());

        Assert.Equal("MIST0229", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Same(at, Assert.Single(found.About));
        Assert.Equal(["conn (Gauge from context through Tune)", "borrow", "frozen"], Args(found));
    }

    [Fact]
    public void AContextReadRefusedBesideAMoveReportsUseAfterMoveAtTheReadingCall()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var argument = Ref(conn, 46);
        var parameter = new Parameter("c", r.Gauge);
        var at = UsesFragments.Call(Member("Bump", parameter), null, argument);
        var read = Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, at.Method));
        var passed = Use(new Place(conn), UseAction.Move, argument, Holder.Owner, made: parameter);
        var found = Single(Beside(read, passed), r.View());

        Assert.Equal("MIST0227", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Same(at, Assert.Single(found.About));
        Assert.Equal(["conn (Gauge from context through Bump)", "moved"], Args(found));
    }

    [Fact]
    public void AContextReadRefusedBesideALeaseOfItsCallReportsLeaseViolationAtTheRefusedUse()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var argument = Ref(conn, 47);
        var parameter = new Parameter("c", r.Gauge);
        var at = UsesFragments.Call(Member("Bump", parameter), null, argument);
        var read = Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, at.Method));
        var passed = Use(new Place(conn), UseAction.Freeze, argument, Holder.Borrowed, made: parameter);

        var atCall = Single(Beside(read, passed), r.View());
        var atArgument = Single(Beside(passed, read), r.View());

        Assert.Equal("MIST0229", atCall.Descriptor.Number.Value);
        Assert.Same(at.Node, atCall.At);
        Assert.Same(at, Assert.Single(atCall.About));
        Assert.Equal(["conn (Gauge from context through Bump)", "borrow", "frozen"], Args(atCall));
        Assert.Equal("MIST0229", atArgument.Descriptor.Number.Value);
        Assert.Same(argument.Node, atArgument.At);
        Assert.Same(argument, Assert.Single(atArgument.About));
        Assert.Equal(["conn (Gauge from context through Bump)", "freeze", "borrowed"], Args(atArgument));
    }

    [Fact]
    public void AMoveBesideAnEarlierContextReadOfItsCallIsALeaseViolationAtTheMovingOperand()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var argument = Ref(conn, 49);
        var parameter = new Parameter("c", r.Gauge);
        var at = UsesFragments.Call(Member("Bump", parameter), null, argument);
        var read = Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, at.Method));
        var passed = Use(new Place(conn), UseAction.Move, argument, Holder.Owner, made: parameter);
        var found = Single(Beside(passed, read), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(argument.Node, found.At);
        Assert.Equal(["conn (Gauge from context through Bump)", "move", "borrowed"], Args(found));
    }

    [Fact]
    public void AUseRefusedByAGrantAContextReadMadeNamesTheContextTypeAndTheReadingMember()
    {
        var t = r.Local("t");
        var watch = UsesFragments.Call(Member("Watch"), null);
        var grant = new Grant(new Place(g), Holder.Borrowed, t, watch, new ReadThrough(r.Gauge, watch.Method));
        var found = Single(new Refusal(Use(new Place(g), UseAction.Borrow, gRef, Holder.Owner, UseRole.Receiver, Member("Read")), Lent: grant), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["g (Gauge from context through Watch)", "borrow", "borrowed"], Args(found));
    }

    [Fact]
    public void AContextReadThroughAnOperatorOrAConversionNamesItAsItIsDeclared()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var at = Ref(conn, 50);
        var grant = new Grant(new Place(conn), Holder.Frozen, g, gRef);
        var plus = new Operator(OperatorKind.Plus, r.Gauge, [new Parameter("a", r.Gauge), new Parameter("b", r.Gauge)], default);
        var widen = new CastOperator(r.Gauge, new Parameter("value", r.Engine), isImplicit: true, default);

        string spelledThrough(object member)
        {
            return Args(Single(new Refusal(Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, member)), Lent: grant), r.View()))[0];
        }

        Assert.Equal("conn (Gauge from context through operator +)", spelledThrough(plus));
        Assert.Equal("conn (Gauge from context through implicit operator Gauge)", spelledThrough(widen));
    }

    [Fact]
    public void AContextReadOfTheValueAReadingMemberInheritsNamesOnlyTheContextTypeAndTheMember()
    {
        var at = UsesFragments.Call(Member("Tune"), null);
        var inherited = new Place(new Installed(r.Gauge, Holder.Frozen));
        var read = Use(inherited, UseAction.Borrow, at, Holder.Frozen, UseRole.Installed, new ReadThrough(r.Gauge, at.Method));
        var found = Single(new Refusal(read, Lent: new Grant(inherited, Holder.Frozen, g, gRef)), r.View());

        Assert.Equal(["Gauge from context through Tune", "borrow", "frozen"], Args(found));
    }

    [Fact]
    public void AContextReadOfAnAsyncBlockNamesTheBlock()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(51), HandBuiltModel.Block(), r.Gauge, isValueTask: false);
        var read = Use(new Place(conn), UseAction.Borrow, block, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, block));
        var found = Single(new Refusal(read, Moved: new Place(conn), MovedAt: gRef), r.View());

        Assert.Equal(["conn (Gauge from context through the async block)", "moved"], Args(found));
    }

    [Fact]
    public void AContextReadThatNamesNoMemberIsNotReportedWithoutOne()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var at = Ref(conn, 52);
        var read = Use(new Place(conn), UseAction.Borrow, at, Holder.Borrowed, UseRole.Installed, new ReadThrough(r.Gauge, null));

        Pinned(() => Single(new Refusal(read, Moved: new Place(conn), MovedAt: gRef), r.View()), nameof(D.UseAfterMove));
        Pinned(() => Single(new Refusal(read, Lent: new Grant(new Place(conn), Holder.Frozen, g, gRef)), r.View()), nameof(D.LeaseViolation));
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
    public void ARepeatedProjectionKeepsDistinctStorageFailuresAtOneSite()
    {
        var step = new FlowStep(FlowStepKind.Evaluate, gRef);
        var missing = new RowRefusal(RowReason.RetainedArrayLease, gRef, "the destination must be empty");
        var escaping = new RowRefusal(RowReason.RetainedArrayLease, gRef, "the lender must outlive the receiver");
        var first = OwnershipReports.Of(step, new StepRefusals([], [missing]), r.View());
        var second = OwnershipReports.Of(step, new StepRefusals([], [missing, escaping]), r.View());

        Assert.Collection(OwnershipReports.Once(first.Concat(second)), _ => { }, _ => { });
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