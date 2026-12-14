using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.ReportFragments;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipReportDecisionTests
{
    private readonly ReportFragments r = new();
    private readonly LocalVariable g;
    private readonly LocalReferenceExpression gRef;

    public OwnershipReportDecisionTests()
    {
        g = r.Local("g");
        gRef = Ref(g, 7);
    }

    [Theory]
    [InlineData("lambda", "this lambda")]
    [InlineData("async block", "this async block")]
    [InlineData("root", "this body")]
    [InlineData("field", "'Inner'")]
    [InlineData("indexer", "'this[]'")]
    public void AReceiverUseRefusedByTheBodysTierNamesTheBodyItIsIn(string body, string scope)
    {
        object within = body switch
        {
            "lambda" => new LambdaExpression(HandBuiltModel.Node(30), [], gRef, null, false, r.Gauge),
            "async block" => new AsyncBlockExpression(HandBuiltModel.Node(31), HandBuiltModel.Block(), r.Gauge, isValueTask: false),
            "root" => HandBuiltModel.Block(),
            "field" => r.Inner,
            _ => new Indexer(r.Gauge, [new Parameter("i", r.Gauge)], default),
        };
        var self = new ThisExpression(HandBuiltModel.Node(9), r.Gauge);
        var refusal = new Refusal(Use(BodyView.ThisPlace, UseAction.Borrow, self, Holder.Frozen), Holder: Holder.Frozen);

        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, self), new StepRefusals([refusal], []), r.View(), within));

        Assert.Same(D.EffectiveThisTierInsufficient, found.Descriptor);
        Assert.Equal(["borrow", "this", scope, "frozen", "borrowed"], Args(found));
    }

    [Theory]
    [InlineData("moved", "'v' has been moved before this use")]
    [InlineData("lent", "this use would write to it while a frozen lease of it is outstanding")]
    [InlineData("beside", "this use conflicts with another use of the same call")]
    public void NoTierFitsSaysWhichRefusalLeftTheLocalWithoutOne(string refused, string reason)
    {
        var v = r.Local("v", Holder.ReadonlyRef);
        var at = Ref(v, 70);
        var use = Use(new Place(v), UseAction.Write, at, Holder.ReadonlyRef);
        var refusal = refused switch
        {
            "moved" => new Refusal(use, Moved: new Place(v), MovedAt: gRef),
            "lent" => new Refusal(use, Lent: new Grant(new Place(v), Holder.Frozen, g, gRef)),
            _ => new Refusal(use, Beside: Use(new Place(v), UseAction.Freeze, Ref(v, 71))),
        };

        var found = Assert.Single(OwnershipReports.NoTierFits(v, refusal, r.View()));

        Assert.Same(D.NoTierFits, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["v", reason], Args(found));
    }

    [Fact]
    public void ALeaseLocalDeclaredWithoutASourceIsGivenNothingAtItsDeclaration()
    {
        var f = r.Local("f", Holder.Frozen, declaredAt: 61, type: r.Engine);
        var declaration = new LocalDeclarationStatement(f, null);

        var found = Single(new RowRefusal(RowReason.LeaseOfUnownedValue, declaration, f), r.View());

        Assert.Same(D.LeaseOfUnownedValue, found.Descriptor);
        Assert.Same(f.DeclarationNode, found.At);
        Assert.Empty(found.About);
        Assert.Equal(["frozen", "f", "nothing"], Args(found));
    }

    [Fact]
    public void ALeaseMovedIntoAParameterWithoutANameSaysThisParameter()
    {
        var b = r.Local("b", Holder.Borrowed);
        var passed = Ref(b, 14);

        var found = Single(new Refusal(Use(new Place(b), UseAction.Move, passed, Holder.Borrowed, made: new Parameter("", r.Gauge)), Holder: Holder.Borrowed), r.View());

        Assert.Same(D.LentReferenceEscapes, found.Descriptor);
        Assert.Equal(["pass", "borrowed", "b", "to this parameter"], Args(found));
        Assert.StartsWith("Cannot pass borrowed 'b' to this parameter:", DiagnosticRenderer.Render(found.Descriptor, [.. found.Args]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("async block", "the async block")]
    [InlineData("explicit conversion", "'explicit operator Gauge'")]
    [InlineData("indexer", "'this[]'")]
    public void AContextReadTheInstalledValueCannotSupplyNamesTheConsumer(string through, string consumer)
    {
        object member = through switch
        {
            "async block" => new AsyncBlockExpression(HandBuiltModel.Node(51), HandBuiltModel.Block(), r.Gauge, isValueTask: false),
            "explicit conversion" => new CastOperator(r.Gauge, new Parameter("value", r.Engine), isImplicit: false, default),
            _ => new Indexer(r.Gauge, [new Parameter("i", r.Gauge)], default),
        };
        var conn = r.Local("conn", Holder.Frozen);
        var use = Use(new Place(conn), UseAction.Borrow, gRef, Holder.Frozen, UseRole.Installed, new ReadThrough(r.Gauge, member));

        var found = Single(new Refusal(use, Holder: Holder.Frozen), r.View());

        Assert.Same(D.ContextReadTierInsufficient, found.Descriptor);
        Assert.Equal(["Gauge", consumer, "conn", "frozen", "borrowed"], Args(found));
    }

    [Theory]
    [InlineData(true, "the caller still holds the receiver")]
    [InlineData(false, "the expression is not proved to create a fresh value")]
    public void AnExtensionClonesUnfreshReturnSaysWhyItIsNotFresh(bool receiver, string reason)
    {
        var block = new ExtensionBlock("c", "Probe", new Scope(null), null) { ResolvedReceiverType = r.Gauge };
        var clone = new Method("Clone", r.Gauge, [], default) { DeclaringBlock = block };
        var self = new LocalVariable("c", r.Gauge) { IsReceiver = true };
        Expression returned = receiver
            ? Ref(self, 18)
            : new CoalesceExpression(HandBuiltModel.Node(18), Ref(self), Ref(r.Local("spare")), r.Gauge);

        var found = Assert.Single(OwnershipReports.CloneReturns(clone, [returned], r.View()));

        Assert.Same(D.CloneReturnNotFresh, found.Descriptor);
        Assert.Same(returned.Node, found.At);
        Assert.Equal(["Clone", "Gauge", reason], Args(found));
    }

    [Fact]
    public void AMovingTuplePatternOnALeaseIsMovingPatternSourceNotOwner()
    {
        var b = r.Local("b", Holder.Borrowed);
        var pattern = PatternFragments.Tuple(r.Gauge, null, true);
        var at = Ref(b, 13);

        var found = Single(new Refusal(Use(new Place(b), UseAction.Move, at, Holder.Borrowed), Holder: Holder.Borrowed), r.View(), new FlowStep(FlowStepKind.Run, pattern));

        Assert.Same(D.MovingPatternSourceNotOwner, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal(["b", "a borrowed lease"], Args(found));
    }

    [Theory]
    [InlineData((int)RefOperandKind.Binding, (int)Holder.Owner, null, "the owned value of this expression")]
    [InlineData((int)RefOperandKind.Receiver, (int)Holder.Frozen, "this", "the frozen lease 'this'")]
    public void AValuePassedByBareRefIsNamedByWhatHoldsIt(int operand, int holder, string? name, string value)
    {
        var at = Ref(g, 18);
        var row = new RowRefusal(RowReason.PassedByRef, at, new Parameter("p", r.Gauge), ValueName: name, Holder: (Holder)holder, RefOperand: (RefOperandKind)operand);

        var found = Single(row, r.View());

        Assert.Same(D.ValuePassedByBareRef, found.Descriptor);
        Assert.Same(at.Node, found.At);
        Assert.Equal([value, "p"], Args(found));
    }

    [Fact]
    public void AViewRefusedByAGrantNamesTheViewAndAReceiverTheDropBodyHoldsIsOwned()
    {
        var viewed = Single(new Refusal(Use(new Place(g), UseAction.LiveView, gRef), Lent: new Grant(new Place(g), Holder.BorrowedRef, g, gRef)), r.View());
        r.This = Holder.Dropping;
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(81), null, new Method("Run", r.Gauge, [], default), r.Gauge);
        var captured = Single(new RowRefusal(RowReason.Captured, reference, BodyView.ThisRoot), r.View());

        Assert.Equal(["g", "view", "borrowed ref"], Args(viewed));
        Assert.Equal(["the receiver 'this'", "owned", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], Args(captured));
    }

    [Theory]
    [InlineData(false, "g[1]")]
    [InlineData(true, "g[^1]")]
    public void AnElementRefusalNamesTheDirectionOfItsIndex(bool fromEnd, string expected)
    {
        var place = new Place(g).Field(new ElementPosition(fromEnd, (Int128)1));

        var found = Single(new Refusal(Use(place, UseAction.Read, gRef), Moved: place), r.View());

        Assert.Equal([expected, "moved"], Args(found));
    }

    [Fact]
    public void APropertyStoredInPlaceIsSpelledAsAMemberOfItsHolder()
    {
        var current = new Property("Current", r.Gauge, default);

        var found = Single(new Refusal(Use(Under(BodyView.ThisRoot, current), UseAction.Read, gRef), Moved: Under(BodyView.ThisRoot, current)), r.View());

        Assert.Equal(["this.Current", "moved"], Args(found));
    }

    [Fact]
    public void AUseAtALoopADeconstructionOrADeclarationIsReportedAtTheSyntaxThatNamesIt()
    {
        var items = Ref(r.Local("items"), 94);
        var pair = Ref(r.Local("pair"), 95);
        var initial = Ref(g, 96);
        var x = r.Local("x", declaredAt: 97);
        var cases = new (object At, object Expected)[]
        {
            (new ForEachStatement(r.Local("item", declaredAt: 98), items, HandBuiltModel.Block()), items.Node),
            (new TupleDeconstructionStatement([r.Local("a", declaredAt: 99)], pair), pair.Node),
            (new LocalDeclarationStatement(x, initial), x.DeclarationNode!),
        };

        foreach(var (at, expected) in cases)
        {
            var found = Single(new Refusal(Use(new Place(g), UseAction.Read, at), Moved: new Place(g)), r.View());

            Assert.Same(expected, found.At);
            Assert.Empty(found.About);
        }
    }
}