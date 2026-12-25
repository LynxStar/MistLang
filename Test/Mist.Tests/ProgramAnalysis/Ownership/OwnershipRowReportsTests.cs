using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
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
        var found = Single(new RowRefusal(RowReason.Shared, gRef, field, ValueName: "g"), r.View());

        Assert.Same(D.OwnedValueInNonOwningField, found.Descriptor);
        Assert.Same(gRef.Node, found.At);
        Assert.Equal(["g", "Kept"], Args(found));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedValueSharedWithAParameterOrLocalReportsBothTypes(bool parameter)
    {
        var at = Ref(r.Local("engine", type: r.Engine));
        var destination = parameter ? (object)new Parameter("p", new TypeParameter("T", 0, new Scope(null), null)) : r.Local("x");
        var found = Single(new RowRefusal(RowReason.Shared, at, destination, r.Engine, r.Gauge, ValueName: "engine"), r.View());

        Assert.Equal("MIST0621", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["'engine'", "Engine", "Gauge"], Args(found));
    }

    [Fact]
    public void ASharedForEachBindingNamesTheElementAndItsTypeAtTheCollection()
    {
        var collection = Ref(r.Local("items"));
        var local = r.Local("item");
        var found = Single(new RowRefusal(RowReason.Shared, collection, local, r.Engine, r.Gauge, ValueRole: "the enumerated value"), r.View());

        Assert.Equal("MIST0621", found.Descriptor.Number.Value);
        Assert.Same(collection.Node, found.At);
        Assert.Equal(["the enumerated value", "Engine", "Gauge"], Args(found));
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

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Equal(["the value this with scope installs", "frozen", "async operand",
            "an async task may use an enclosing owned value only as a lease argument, which it holds until it is awaited"], Args(found));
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
    public void ThisCapturedByAFunctionValueNamesTheReceiver()
    {
        var method = new Method("Run", r.Gauge, [], default);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(81), null, method, r.Gauge);
        var found = Single(new RowRefusal(RowReason.Captured, reference, BodyView.ThisRoot), r.View());

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Same(reference.Node, found.At);
        Assert.Equal(["the receiver 'this'", "borrowed", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], Args(found));
    }

    [Fact]
    public void ThisUsedInsideAnAsyncOperandNamesTheReceiverAndTheAsyncOperand()
    {
        var self = new ThisExpression(HandBuiltModel.Node(31), r.Gauge);
        var lifted = new AsyncExpression(HandBuiltModel.Node(32), self, r.Gauge, true);
        var row = new RowRefusal(RowReason.Captured, self, BodyView.ThisRoot);
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, lifted), new StepRefusals([], [row]), r.View()));

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Same(self.Node, found.At);
        Assert.Equal(["the receiver 'this'", "borrowed", "async operand",
            "an async task may use an enclosing owned value only as a lease argument, which it holds until it is awaited"], Args(found));
    }

    [Fact]
    public void AContextValueReadByAnAsyncBlockNamesTheContextType()
    {
        var block = new AsyncBlockExpression(HandBuiltModel.Node(33), HandBuiltModel.Block(), r.Gauge, false);
        var found = Single(new RowRefusal(RowReason.Captured, block, r.Gauge), r.View());

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Equal(["the context value of 'Gauge'", "(none)", "async block",
            "an async task may use an enclosing owned value only as a lease argument, which it holds until it is awaited"], Args(found));
    }

    [Fact]
    public void AFunctionValueThatReadsContextNamesTheContextValue()
    {
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(81), null, Member("Run"), r.Gauge);
        var found = Single(new RowRefusal(RowReason.Captured, reference, r.Engine), r.View());

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Equal(["the context value of 'Engine'", "(none)", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], Args(found));
        Assert.StartsWith("Cannot capture the context value of 'Engine' in this function value", DiagnosticRenderer.Render(found.Descriptor, [.. found.Args]));
    }

    [Fact]
    public void ACapturedTemporaryReceiverNamesTheReceiverAndTheFunctionValue()
    {
        var receiver = new NewExpression(HandBuiltModel.Node(18), r.Engine, [], null, [], []);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(81), receiver, Member("Run"), r.Gauge);
        var row = new RowRefusal(RowReason.Captured, receiver, receiver);
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, reference), new StepRefusals([], [row]), r.View()));

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Same(receiver.Node, found.At);
        Assert.Equal(["the temporary receiver", "(none)", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], Args(found));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFunctionValueNamesTheFieldOrLocalItCaptures(bool field)
    {
        Expression receiver = field
            ? new MemberAccessExpression(HandBuiltModel.Node(18), gRef, r.Inner.Name, r.Gauge)
            : gRef;
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(81), receiver, Member("Run"), r.Gauge);
        var row = new RowRefusal(RowReason.Captured, receiver, g, CapturedField: field ? new Place(g).Field(r.Inner) : null);
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, named), new StepRefusals([], [row]), r.View()));
        var reason = "a function value can be called after the value it captured has been moved or has ended";

        Assert.Equal(field ? "MIST0624" : "MIST0269", found.Descriptor.Number.Value);
        Assert.Same(receiver.Node, found.At);
        Assert.Equal(field
            ? ["the field receiver g.Inner", "(none)", "function value", reason]
            : new[] { "owned", "g", "function value", reason }, Args(found));
    }

    [Fact]
    public void AFunctionValueNamesTheReceiverSelectedByAnExpression()
    {
        var receiver = new CoalesceExpression(HandBuiltModel.Node(18), gRef, Ref(r.Local("spare")), r.Gauge);
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(81), receiver, Member("Run"), r.Gauge);
        var row = new RowRefusal(RowReason.Captured, receiver, g, HasReceiverAlternatives: true);
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, named), new StepRefusals([], [row]), r.View()));

        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Same(receiver.Node, found.At);
        Assert.Equal(["the receiver selected by this expression", "(none)", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], Args(found));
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
        var found = Single(new RowRefusal(RowReason.PassedByRef, at, new Parameter("p", r.Engine), ValueName: "engine", Holder: Holder.Owner, RefOperand: RefOperandKind.Binding), r.View());

        Assert.Same(D.OwnedPassedByRef, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["owned binding", "engine", "p"], Args(found));
        Pinned(() => Single(new RowRefusal(RowReason.PassedByRef, at, engine), r.View()), nameof(D.OwnedPassedByRef));
    }

    [Fact]
    public void ABareRefRefusalNamesTheOwnedBindingThroughAnImplicitConversion()
    {
        var engine = r.Local("engine", type: r.Engine);
        var at = new ImplicitConversionExpression(HandBuiltModel.Node(18), Ref(engine), r.Gauge, []);
        var found = Single(new RowRefusal(RowReason.PassedByRef, at, new Parameter("p", r.Gauge), ValueName: "engine", Holder: Holder.Owner, RefOperand: RefOperandKind.Binding), r.View());

        Assert.Equal("MIST0509", found.Descriptor.Number.Value);
        Assert.Equal(["owned binding", "engine", "p"], Args(found));
    }

    [Fact]
    public void AnOwningFieldOfABorrowedReceiverPassedByBareRefNamesTheFieldAndParameter()
    {
        var holder = r.Local("holder", Holder.Borrowed);
        var at = OwnedSlotFragments.Access(Ref(holder), r.Inner);
        var row = new RowRefusal(RowReason.PassedByRef, at, new Parameter("target", r.Inner.Type),
            ValueName: "holder.Inner", Holder: Holder.Borrowed, RefOperand: RefOperandKind.OwningField);

        var found = Single(row, r.View());

        Assert.Equal("MIST0509", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["owned field", "holder.Inner", "target"], Args(found));
    }

    [Theory]
    [InlineData(false, "the frozen lease 'lease'")]
    [InlineData(true, "the slot borrow 'lease'")]
    public void ALeaseOrSlotBorrowPassedByBareRefReportsItsRole(bool slot, string value)
    {
        var at = Ref(r.Local("lease", type: r.Engine), 18);
        var row = new RowRefusal(RowReason.PassedByRef, at, new Parameter("p", r.Engine), ValueName: "lease", Holder: slot ? Holder.BorrowedRef : Holder.Frozen, RefOperand: RefOperandKind.Binding);
        var found = Single(row, r.View());

        Assert.Equal("MIST0623", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal([value, "p"], Args(found));
        Assert.Equal($"Cannot pass {value} to bare ref parameter 'p': a bare 'ref' carries no ownership tier.",
            DiagnosticRenderer.Render(found.Descriptor, [.. found.Args]));
    }

    [Fact]
    public void AFieldOfABackingFieldAliasedOrEscapingByReferenceNamesThePropertyAndTheField()
    {
        var property = new Property("Current", r.Gauge, default);
        var at = OwnedSlotFragments.Access(new BackingFieldReferenceExpression(HandBuiltModel.Node(22), property), r.V);
        var pin = new Method("Pin", r.Gauge, [], new MemberModifiers { IsRef = true });

        Assert.Equal(["Current.V"], Args(Single(new RowRefusal(RowReason.OwnedLocationAliasedByRef, at), r.View())));
        Assert.Equal(["Pin", "Current.V"], Args(Single(new RowRefusal(RowReason.RefResultOutlivesFieldGrant, at, pin, ValueName: "Current.V"), r.View())));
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
        var found = Single(new RowRefusal(RowReason.RefResultOutlivesFieldGrant, at, pin, ValueName: "g.V"), r.View());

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
        var found = Single(new RowRefusal(RowReason.RefResultOutlivesFieldGrant, at, pin, ValueName: "Count"), r.View());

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
        var found = Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, gRef, Member("ToText"), r.Gauge, ValueName: "g"), r.View());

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
        var found = Single(new RowRefusal(RowReason.ObligationPassedToClr, at, new Passed(Member("Sink"), new Parameter("p", r.Ticket)), r.Ticket, ValueName: "k"), r.View());

        Assert.Same(D.ObligationPassedToClr, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["'k'", "linear", "Ticket", "p", "Sink"], Args(found));
        Pinned(() => Single(new RowRefusal(RowReason.ObligationPassedToClr, at), r.View()), nameof(D.ObligationPassedToClr));
    }

    [Fact]
    public void ACoalescingArgumentPassedToDotNetReportsItsResultType()
    {
        var optional = new UnionType([r.Ticket, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var left = Ref(r.Local("maybeTicket", type: optional));
        var right = Ref(r.Local("spareTicket", type: r.Ticket));
        var at = new CoalesceExpression(HandBuiltModel.Node(19), left, right, r.Ticket);
        var parameter = new Parameter("record", r.Ticket);
        var row = new RowRefusal(RowReason.ObligationPassedToClr, at, new Passed(Member("Import", parameter), parameter), r.Ticket);
        var found = Single(row, r.View());

        Assert.Equal("MIST0598", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["'the value of this expression'", "linear", "Ticket", "record", "Import"], Args(found));
    }

    [Fact]
    public void AnObligationInASwitchArgumentCanDescribeASelectedValue()
    {
        r.Ticket.BaseType = r.Engine;
        var ticket = Ref(r.Local("ticket", type: r.Ticket));
        var widened = new ImplicitConversionExpression(HandBuiltModel.Node(), ticket, r.Engine, []);
        var at = PatternFragments.Switch(gRef, r.Engine, PatternFragments.Arm(PatternFragments.Any(r.Gauge), widened));
        var parameter = new Parameter("record", r.Engine);
        var row = new RowRefusal(RowReason.ObligationPassedToClr, at, new Passed(Member("Import", parameter), parameter), r.Ticket,
            ValueRole: "a value selected by this expression");
        var found = Single(row, r.View());

        Assert.Equal("MIST0598", found.Descriptor.Number.Value);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["a value selected by this expression", "linear", "Ticket", "record", "Import"], Args(found));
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
        var found = Single(new RowRefusal(RowReason.PendingTaskEscapes, passed, new Lending(new Place(g), null), Escape: new TaskEscape("pass", "task 't'")), r.View());

        Assert.Same(D.PendingTaskEscapes, found.Descriptor);
        Assert.Same(passed.Node, found.At);
        Assert.Equal(["pass", "task 't'", "g", "(none)"], Args(found));
        Assert.Equal(["capture", "a task it captures", "Engine", "The call reads 'Engine' from context through 'Fetch'"], Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, lambda, context, Escape: new TaskEscape("capture", "a task it captures")), r.View())));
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

        Assert.Equal(["return", "this task", "conn", "The call reads 'Engine' from context through 'Fetch'"], Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, call, new Lending(new Place(conn), read), Escape: new TaskEscape("return", "this task")), r.View())));
        Assert.Equal("The async block reads 'Engine' from context", Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, block, new Lending(new Place(conn), read with { Member = block }), Escape: new TaskEscape("return", "this task")), r.View()))[3]);
        Pinned(() => Single(new RowRefusal(RowReason.PendingTaskEscapes, call, new Lending(new Place(conn), read with { Member = null }), Escape: new TaskEscape("return", "this task")), r.View()), nameof(D.PendingTaskEscapes));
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
            return Args(Single(new RowRefusal(RowReason.PendingTaskEscapes, lifted, new Lending(new Place(conn), new ReadThrough(r.Engine, member)), Escape: new TaskEscape("return", "this task")), r.View()))[3];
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
    public void AnAssignmentToALeaseNameReportsRebindingEvenWithoutAGrant()
    {
        var b = r.Local("b", Holder.Borrowed);
        var target = Ref(b, 40);
        var found = Single(new RowRefusal(RowReason.LeaseNameAssigned, target, Holder: Holder.Borrowed), r.View());

        Assert.Equal("MIST0622", found.Descriptor.Number.Value);
        Assert.Same(target.Node, found.At);
        Assert.Equal(["b", "borrowed"], Args(found));
        Assert.Equal("Cannot assign to 'b': it is a borrowed lease name and cannot be rebound.", DiagnosticRenderer.Render(found.Descriptor, [.. found.Args]));
    }

    [Fact]
    public void AnAssignmentToThisHeldAsALeaseNamesThisAndItsLevel()
    {
        var target = new ThisExpression(HandBuiltModel.Node(41), r.Gauge);
        var found = Single(new RowRefusal(RowReason.LeaseNameAssigned, target, Holder: Holder.Frozen), r.View());

        Assert.Equal("MIST0622", found.Descriptor.Number.Value);
        Assert.Equal(["this", "frozen"], Args(found));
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