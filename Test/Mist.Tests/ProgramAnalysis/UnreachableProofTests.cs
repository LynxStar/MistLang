using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class UnreachableProofTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData(0L, "MIST0271")]
    [InlineData(1L, null)]
    public void LiteralInFalseBranchMustSatisfyTheRefinement(long value, string? expected)
    {
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        Check(expected, If(h.Literal(false), Need(h.Literal(value, offset: 24), positive)));
    }

    [Fact]
    public void AnUnknownLengthInAFalseBranchIsNotProvenPositive()
    {
        var n = Local(h.Int);
        var length = h.Length(Local(h.Sequence(), "args"));
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        Check("MIST0272", If(h.Literal(false), Give(n, length), Need(Read(n.Local, 24), positive)));
    }

    [Theory]
    [InlineData("outer")]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("return")]
    [InlineData("break")]
    public void TheWrittenPathSuppliesItsFacts(string path)
    {
        var n = Local(h.Int);
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        var guard = h.Binary(n, BinaryOperatorKind.GreaterThan, h.Literal(0L));
        var check = Need(Read(n.Local, 24), positive);
        var branch = path switch
        {
            "outer" => If(guard, If(h.Literal(false), check)),
            "left" => If(h.And(guard, h.Literal(false)), check),
            "right" => If(h.And(h.Literal(false), guard), check),
            "return" => If(guard, new ReturnStatement(null, null), check),
            "break" => If(guard, new WhileStatement(h.Literal(true), HandBuiltModel.Block(new BreakStatement(), check))),
            _ => throw new ArgumentOutOfRangeException(nameof(path)),
        };

        Check(null, branch);
    }

    [Fact]
    public void AContradictoryGuardEstablishesItsBoundWithoutProvingEverything()
    {
        var n = Local(h.Int);
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        var guard = h.Binary(n, BinaryOperatorKind.GreaterThan, h.Literal(0L));

        Check("MIST0271", Give(n, h.Literal(0L)), If(guard, Need(Read(n.Local), positive), Need(h.Literal(0L, offset: 24), positive)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritesInADisconnectedRegionStayThere(bool afterReturn)
    {
        var n = Local(h.Int);
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        var write = Evaluate(Assign(n, h.Literal(0L)));
        var refused = Need(Read(n.Local, 24), positive);
        var branch = afterReturn
            ? If(Local(h.Bool), new ReturnStatement(null, null), write, refused)
            : If(h.Literal(false), write, refused);

        Check("MIST0271", Give(n, h.Literal(1L)), branch, Need(Read(n.Local), positive));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothUntakenAlternativesContributeAtTheirJoin(bool knownNonnegative)
    {
        var n = Local(h.Int);
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        var first = h.And(h.Binary(n, BinaryOperatorKind.GreaterThan, h.Literal(0L)), h.Literal(false));
        var second = h.And(h.Binary(Read(n.Local), BinaryOperatorKind.LessThan, h.Literal(0L)), h.Literal(false));
        var branch = If(h.Binary(first, BinaryOperatorKind.LogicalOr, second), Need(Read(n.Local, 24), positive));
        Check("MIST0272", knownNonnegative ? If(h.Binary(Read(n.Local), BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)), branch) : branch);
    }

    private void Check(string? expected, params Statement[] statements)
    {
        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
        RefinedPositionProofTests.AssertReportedAtTheValue(findings, expected);
    }
}