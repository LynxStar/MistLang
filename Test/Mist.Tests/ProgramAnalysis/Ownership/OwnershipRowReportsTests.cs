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
public sealed class OwnershipRowReportsTests
{
    private readonly ReportFragments r = new();
    private readonly LocalVariable g;
    private readonly LocalReferenceExpression gRef;

    public OwnershipRowReportsTests()
    {
        g = r.Local("g");
        gRef = Ref(g, 7);
    }

    private Method Member(string name, params Parameter[] parameters)
    {
        return new Method(name, r.Gauge, [.. parameters], default);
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

        Assert.Equal(["frozen", "the value this with scope installs", "async operand"], Args(found)[..3]);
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
        var row = new RowRefusal(RowReason.Captured, self, BodyView.ThisRoot);
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, lifted), new StepRefusals([], [row]), r.View()));

        Assert.Equal("MIST0269", found.Descriptor.Number.Value);
        Assert.Same(self.Node, found.At);
        Assert.Equal(["borrowed", "this", "async operand", "an async task may use an enclosing owned value only as a lease argument, which it holds until it is awaited"], Args(found));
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

        Pinned(() => Single(new RowRefusal(RowReason.Captured, lambda), r.View()), nameof(D.CapturedBinding));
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
    public void AFieldOfABackingFieldAliasedOrEscapingByReferenceNamesThePropertyAndTheField()
    {
        var property = new Property("Current", r.Gauge, default);
        var at = OwnedSlotFragments.Access(new BackingFieldReferenceExpression(HandBuiltModel.Node(22), property), r.V);
        var pin = new Method("Pin", r.Gauge, [], new MemberModifiers { IsRef = true });

        Assert.Equal(["Current.V"], Args(Single(new RowRefusal(RowReason.OwnedLocationAliasedByRef, at), r.View())));
        Assert.Equal(["Pin", "Current.V"], Args(Single(new RowRefusal(RowReason.RefResultOutlivesFieldGrant, at, pin), r.View())));
    }

    [Fact]
    public void AnOwnedLocationAliasedByReferenceNamesTheBackingProperty()
    {
        var property = new Property("Current", r.Engine, default);
        var at = new BackingFieldReferenceExpression(HandBuiltModel.Node(20), property);
        var found = Single(new RowRefusal(RowReason.OwnedLocationAliasedByRef, at), r.View());

        Assert.Equal("MIST0614", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["Current"], Args(found));
    }

    [Fact]
    public void AnOwnedLocationAliasedByReferenceNamesTheLocation()
    {
        var engine = r.Local("engine", type: r.Engine);
        var at = Ref(engine, 19);
        var found = Single(new RowRefusal(RowReason.OwnedLocationAliasedByRef, at), r.View());

        Assert.Equal("MIST0614", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["engine"], Args(found));
    }

    [Fact]
    public void AFieldThatMayEscapeACallsGrantNamesTheFieldAndTheMember()
    {
        var at = OwnedSlotFragments.Access(gRef, r.V);
        var pin = new Method("Pin", r.Gauge, [], new MemberModifiers { IsRef = true });
        var found = Single(new RowRefusal(RowReason.RefResultOutlivesFieldGrant, at, pin), r.View());

        Assert.Equal("MIST0615", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["Pin", "g.V"], Args(found));
    }

    [Fact]
    public void ABackingFieldThatMayEscapeACallsGrantNamesThePropertyAndTheMember()
    {
        var type = new OwnedSlotFragments().Int32;
        var property = new Property("Count", type, default);
        var at = new BackingFieldReferenceExpression(HandBuiltModel.Node(21), property);
        var pin = new Method("Pin", type, [], new MemberModifiers { IsRef = true });
        var found = Single(new RowRefusal(RowReason.RefResultOutlivesFieldGrant, at, pin), r.View());

        Assert.Equal("MIST0615", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["Pin", "Count"], Args(found));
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
        var found = Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, gRef, Member("ToText"), r.Gauge), r.View());

        Assert.Same(D.ClrMemberOnOwnedValue, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["ToText", "'g'", "Gauge", "Declare the member on the owned type, or read the fields you need and pass those to .NET."], Args(found));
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
        var found = Single(new RowRefusal(RowReason.ClrResultUnproven, gRef, make, r.Gauge), r.View());

        Assert.Same(D.ClrResultUnproven, found.Descriptor);
        Assert.Equal(["Make", "Gauge"], Args(found));
        var current = new Property("Current", r.Gauge, default);
        var projected = Single(new RowRefusal(RowReason.ClrResultUnproven, loop, current, r.Engine), r.View());

        Assert.Equal("MIST0597", projected.Descriptor.Number.Value);
        Assert.Equal(["Current", "Engine"], Args(projected));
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
    public void ADeclaredConstructorOfAGenericTypeIsNamedWithoutItsArityMarkerAsAnImplicitOneIs()
    {
        var conn = r.Local("conn", Holder.Borrowed);
        var shelf = OwnedSlotFragments.Class("Shelf<>", new MemberModifiers { IsOwned = true });
        var declared = new Constructor("Shelf<>", shelf, [], default) { DeclaringType = shelf };
        var lifted = new AsyncExpression(HandBuiltModel.Node(22), UsesFragments.New(shelf, declared, []), r.Gauge, isLift: true);
        r.Takes(new ReturnStatement(lifted, r.Gauge), lifted);

        string named(object member)
        {
            return Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, lifted, new Lending(new Place(conn), new ReadThrough(r.Engine, member))), r.View()))[3];
        }

        Assert.Equal("The call reads 'Engine' from context through 'Shelf'", named(declared));
        Assert.Equal(named(shelf), named(declared));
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
}