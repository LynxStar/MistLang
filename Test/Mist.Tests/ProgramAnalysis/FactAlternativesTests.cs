using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FactAlternativesTests
{
    [Theory]
    [InlineData(16, false)]
    [InlineData(1, false)]
    [InlineData(16, true)]
    public void DemoKeepsThePairingUntilTheCapMergesPaths(int cap, bool loop)
    {
        var h = new HandBuiltRefinements();
        var flag = HandBuiltRefinements.Local(h.Bool, "flag");
        var a = HandBuiltRefinements.Local(h.Int, "a");
        var b = HandBuiltRefinements.Local(h.Int, "b");
        var limit = new Parameter("b", h.Int);
        var required = h.Refine(h.Int, ComparisonKind.LessThan, HandBuiltRefinements.Read(new LocalVariable("b", h.Int) { Parameter = limit }), null);
        var needs = new Method("Needs", h.Int, [new Parameter("a", required), limit], new MemberModifiers { IsReadonly = true });
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [a, b], h.Int, needs, [required, h.Int]);
        Statement check = HandBuiltRefinements.Evaluate(call);
        if(loop)
        {
            var i = HandBuiltRefinements.Local(h.Int, "i");
            check = HandBuiltModel.Block(HandBuiltRefinements.Give(i, h.Literal(0L)),
                new WhileStatement(h.Binary(i, BinaryOperatorKind.LessThan, h.Literal(3L)), HandBuiltModel.Block(
                    HandBuiltRefinements.If(h.Binary(i, BinaryOperatorKind.GreaterThan, h.Literal(0L)), HandBuiltRefinements.Evaluate(h.Literal(0L))),
                    check, HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(i, h.Binary(i, BinaryOperatorKind.Add, h.Literal(1L), h.Int))))));
        }

        var body = HandBuiltModel.Block(new LocalDeclarationStatement(a.Local, null), new LocalDeclarationStatement(b.Local, null), new IfStatement(flag,
            HandBuiltModel.Block(HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(a, h.Literal(1L))), HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(b, h.Literal(2L)))),
            HandBuiltModel.Block(HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(a, h.Literal(100L))), HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(b, h.Literal(200L))))),
            check);

        var findings = h.Built.Analyze(new RefinementAnalyzer(cap), body);

        if(cap == 16)
        {
            Assert.Empty(findings);
        }
        else
        {
            var refusal = Assert.Single(findings);
            Assert.Equal("MIST0277", refusal.Number.Value);
            Assert.Contains("after merging paths", refusal.Message);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FillNeedsTheBoundBetweenNAndTheItemsLength(bool constrained)
    {
        var h = new HandBuiltRefinements();
        var items = HandBuiltRefinements.Local(h.Sequence("Span"), "items");
        var parameterType = constrained ? h.Refine(h.Int, ComparisonKind.LessThanOrEqual, h.Length(items), null) : h.Int;
        var n = HandBuiltRefinements.Read(new LocalVariable("n", parameterType) { Parameter = new Parameter("n", parameterType) });
        var i = HandBuiltRefinements.Local(h.Int, "i");
        var loop = new WhileStatement(h.Binary(i, BinaryOperatorKind.LessThan, n), HandBuiltModel.Block(
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(h.At(items, i), i)),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(i, h.Binary(i, BinaryOperatorKind.Add, h.Literal(1L), h.Int)))));

        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(i, h.Literal(0L)), loop);
        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(constrained)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0275", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrConditionsReachTheProofAsSeparateAlternatives(bool safe)
    {
        var h = new HandBuiltRefinements();
        var a = HandBuiltRefinements.Local(h.Int, "a");
        var b = HandBuiltRefinements.Local(h.Int, "b");
        var first = h.And(h.Binary(a, BinaryOperatorKind.Equal, h.Literal(1L)), h.Binary(b, BinaryOperatorKind.Equal, h.Literal(2L)));
        var second = h.And(h.Binary(a, BinaryOperatorKind.Equal, h.Literal(100L)), h.Binary(b, BinaryOperatorKind.Equal, h.Literal(safe ? 200L : 2L)));
        var required = h.Refine(h.Int, ComparisonKind.LessThan, b);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(first, BinaryOperatorKind.LogicalOr, second), HandBuiltRefinements.Need(a, required)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(safe)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0272", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData("spaced constant arms", 7, true)]
    [InlineData("spaced constant arms", 12, true)]
    [InlineData("one arm of spaced constants", 9, true)]
    [InlineData("spaced constant arms", 7, false)]
    [InlineData("one arm of spaced constants", 9, false)]
    public void ArmsTestedOnAnotherValueKeepARelationBetweenTwoValues(string arms, int constants, bool safe)
    {
        var h = new HandBuiltRefinements();
        var a = new LocalVariable("a", h.Int);
        var b = new LocalVariable("b", h.Int);
        var j = new LocalVariable("j", h.Int);
        var k = new LocalVariable("k", h.Int);
        var either = h.Binary(compare(a, BinaryOperatorKind.Equal, j), BinaryOperatorKind.LogicalOr, compare(a, BinaryOperatorKind.Equal, k));
        var condition = h.And(h.And(compare(j, BinaryOperatorKind.LessThan, b), compare(k, safe ? BinaryOperatorKind.LessThan : BinaryOperatorKind.LessThanOrEqual, b)), either);
        var spaced = Enumerable.Range(1, constants).Select(Pattern (arm) => h.Compare(h.Int, ComparisonKind.Equal, arm * 10L)).ToList();
        IReadOnlyList<Pattern> tested = arms == "spaced constant arms" ? spaced : [new DisjunctionPattern(HandBuiltModel.Node(), h.Int, spaced)];
        var switched = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "n"),
            [.. tested.Append(new CatchAllPattern(HandBuiltModel.Node(), h.Int, null)).Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltRefinements.Read(a)))],
            h.Refine(h.Int, ComparisonKind.LessThan, HandBuiltRefinements.Read(b)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.If(condition, HandBuiltRefinements.Evaluate(switched))));

        Assert.Equal(safe ? 0 : tested.Count + 1, findings.Count);
        Assert.All(findings, finding => Assert.Equal("MIST0272", finding.Number.Value));

        Expression compare(LocalVariable left, BinaryOperatorKind kind, LocalVariable right)
        {
            return h.Binary(HandBuiltRefinements.Read(left), kind, HandBuiltRefinements.Read(right));
        }
    }

    [Theory]
    [InlineData(13, true)]
    [InlineData(13, false)]
    public void ARelationBetweenTwoValuesOutlivesASwitchOverAnotherValue(int constants, bool safe)
    {
        var h = new HandBuiltRefinements();
        var a = new LocalVariable("a", h.Int);
        var b = new LocalVariable("b", h.Int);
        var j = new LocalVariable("j", h.Int);
        var k = new LocalVariable("k", h.Int);
        var either = h.Binary(compare(a, BinaryOperatorKind.Equal, j), BinaryOperatorKind.LogicalOr, compare(a, BinaryOperatorKind.Equal, k));
        var condition = h.And(h.And(compare(j, BinaryOperatorKind.LessThan, b), compare(k, safe ? BinaryOperatorKind.LessThan : BinaryOperatorKind.LessThanOrEqual, b)), either);
        var arms = Enumerable.Range(1, constants).Select(Pattern (arm) => h.Compare(h.Int, ComparisonKind.Equal, arm * 10L)).Append(new CatchAllPattern(HandBuiltModel.Node(), h.Int, null));
        var switched = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "n"),
            [.. arms.Select((pattern, arm) => new SwitchArm(HandBuiltModel.Node(), pattern, null, h.Literal((long)arm)))], h.Int);
        var after = HandBuiltRefinements.Need(HandBuiltRefinements.Read(a), h.Refine(h.Int, ComparisonKind.LessThan, HandBuiltRefinements.Read(b)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.If(condition, HandBuiltRefinements.Evaluate(switched), after)));

        Assert.Equal(safe ? [] : ["MIST0272"], findings.Select(finding => finding.Number.Value));

        Expression compare(LocalVariable left, BinaryOperatorKind kind, LocalVariable right)
        {
            return h.Binary(HandBuiltRefinements.Read(left), kind, HandBuiltRefinements.Read(right));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABooleanLocalSelectsItsInitializerAlternative(bool holds)
    {
        var h = new HandBuiltRefinements();
        var i = HandBuiltRefinements.Local(h.Int, "i");
        var n = HandBuiltRefinements.Local(h.Int, "n");
        var ok = HandBuiltRefinements.Local(h.Bool, "ok");
        var required = h.Refine(h.Int, holds ? ComparisonKind.LessThan : ComparisonKind.GreaterThanOrEqual, n);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(ok, h.Binary(i, BinaryOperatorKind.LessThan, n)),
            HandBuiltRefinements.If(holds ? ok : h.Not(ok), HandBuiltRefinements.Need(i, required)));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Fact]
    public void WideningMakesALaterIterationReachAnInitiallyImpossibleBranch()
    {
        var h = new HandBuiltRefinements();
        var i = HandBuiltRefinements.Local(h.Int, "i");
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(i, h.Literal(0L)),
            new WhileStatement(h.Binary(i, BinaryOperatorKind.LessThan, h.Literal(100L)), HandBuiltModel.Block(
                HandBuiltRefinements.If(h.Binary(i, BinaryOperatorKind.GreaterThan, h.Literal(10L)),
                    HandBuiltRefinements.Need(i, h.Refine(h.Int, ComparisonKind.LessThanOrEqual, 10L))),
                HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(i, h.Binary(i, BinaryOperatorKind.Add, h.Literal(1L), h.Int))))));

        Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body)).Number.Value);
    }
}