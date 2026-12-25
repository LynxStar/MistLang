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
public sealed class OwnershipReportLocationTests
{
    private readonly ReportFragments r = new();
    private readonly LocalVariable g;
    private readonly LocalReferenceExpression gRef;

    public OwnershipReportLocationTests()
    {
        g = r.Local("g");
        gRef = Ref(g, 7);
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
    public void AnEndOfADeconstructionTargetIsReportedAtTheTargetNotTheInitializer()
    {
        var a = r.Local("a", declaredAt: 50);
        var b = r.Local("b", declaredAt: 51);
        var deconstruction = new TupleDeconstructionStatement([a, b], gRef);
        var found = Single(new Refusal(Use(new Place(b), UseAction.End, deconstruction), Lent: new Grant(new Place(b), Holder.Borrowed, b, gRef)), r.View());

        Assert.Same(b.DeclarationNode, found.At);
    }

    [Fact]
    public void AnEndOfALoopVariableIsReportedAtTheVariableNotTheCollection()
    {
        var v = r.Local("v", declaredAt: 54);
        var loop = new ForEachStatement(v, gRef, HandBuiltModel.Block());
        var found = Single(new Refusal(Use(new Place(v), UseAction.End, loop), Lent: new Grant(new Place(v), Holder.Borrowed, v, gRef)), r.View());

        Assert.Same(v.DeclarationNode, found.At);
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
    public void AnEndOfAPatternNameTheEndCarriesAsItselfIsReportedAtItsPattern()
    {
        var n = r.Local("n");
        var pattern = PatternFragments.Test(r.Gauge, n);
        r.Declares(pattern, n);
        var found = Single(new Refusal(Use(new Place(n), UseAction.End, n), Lent: new Grant(new Place(n), Holder.Frozen, g, gRef)), r.View());

        Assert.Same(D.LeaseViolation, found.Descriptor);
        Assert.Same(pattern.Node, found.At);
        Assert.Equal(["n", "end", "frozen"], Args(found));
    }

    [Fact]
    public void AnEndAtAWithExitIsReportedAtTheValueTheScopeInstallsSinceTheBindingCarriesNoSyntax()
    {
        var c = r.Local("c", Holder.Borrowed);
        var named = new WithBlockStatement(Ref(g, 52), HandBuiltModel.Block(), c);
        var bare = new WithBlockStatement(Ref(g, 53), HandBuiltModel.Block());
        var held = new Place(new Installed(bare, Holder.Borrowed));
        r.Declares(named, c);

        var atBinding = Single(new Refusal(Use(new Place(c), UseAction.End, named, role: UseRole.Installed), Lent: new Grant(new Place(c), Holder.Frozen, named, gRef)), r.View());
        var atValue = Single(new Refusal(Use(held, UseAction.End, bare, role: UseRole.Installed), Lent: new Grant(held, Holder.Frozen, bare, gRef)), r.View());

        Assert.Same(named.Value.Node, atBinding.At);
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
        r.Takes(list, element);
        var atList = Single(new Refusal(Use(place, UseAction.Read, element), Moved: new Place(g)), r.View());

        Assert.Same(tuple.Node, atTuple.At);
        Assert.Same(list.Node, atList.At);
    }

    [Fact]
    public void EachNodeKindARefusalCanStandAtIsReportedAtTheSyntaxItNames()
    {
        var subpattern = PatternFragments.On(r.Inner, r.Gauge, PatternFragments.Test(r.Gauge));
        var arm = new SwitchArm(HandBuiltModel.Node(90), PatternFragments.Any(r.Gauge), null, gRef);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(91), "Inner", gRef, r.Gauge);
        var block = HandBuiltModel.Block();
        var unsupported = HandBuiltModel.Node(92);
        var scope = new WithBlockStatement(Ref(g, 93), HandBuiltModel.Block());
        var cases = new (object At, object Expected)[]
        {
            (subpattern, subpattern.Node),
            (arm, arm.Node),
            (entry, entry.Node),
            (block, block.Node),
            (new LocalDeclarationStatement(r.Local("x"), gRef), gRef.Node),
            (new Installed(scope, Holder.Borrowed), scope.Value.Node),
            (new ExpressionStatement(gRef), gRef.Node),
            (new ReturnStatement(gRef, r.Gauge), gRef.Node),
            (new UnsupportedStatement(unsupported), unsupported),
        };

        foreach(var (at, expected) in cases)
        {
            Assert.Same(expected, Single(new Refusal(Use(new Place(g), UseAction.Read, at), Moved: new Place(g)), r.View()).At);
        }
    }

    [Fact]
    public void ANodeThatCarriesNoSyntaxCannotBeReported()
    {
        var missing = Assert.Throws<NotSupportedException>(() => Single(new Refusal(Use(new Place(g), UseAction.Read, new BreakStatement()), Moved: new Place(g)), r.View()));

        Assert.Contains(nameof(BreakStatement), missing.Message, StringComparison.Ordinal);
    }
}