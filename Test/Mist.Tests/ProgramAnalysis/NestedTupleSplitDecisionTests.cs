using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class NestedTupleSplitDecisionTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData(0)]
    [InlineData(1, 40)]
    [InlineData(2, 40, 50)]
    public void OnlyTheTuplePositionsActuallyDeconstructedMayHoldLinearValues(int retainedDepth, params int[] refusedOffsets)
    {
        var ordinary = Pair(20, Number(21), Number(22));
        var disciplined = Pair(40, new NewExpression(HandBuiltModel.Node(41), f.Token, [], null, [], []), Number(42));
        var branch = Pair(50, disciplined, Number(51));
        var value = Pair(1, Pair(10, Number(11), ordinary), branch);

        var ordinaryTarget = retainedDepth == 0
            ? (Expression)Local("ordinary", ordinary.Type)
            : Pair(120, Local("x", f.Int32), Local("y", f.Int32));
        var disciplinedTarget = retainedDepth == 0
            ? (Expression)Pair(140, Local("token", f.Token), Local("id", f.Int32))
            : Local("retained", disciplined.Type);
        var branchTarget = retainedDepth == 2
            ? (Expression)Local("branch", branch.Type)
            : Pair(150, disciplinedTarget, Local("last", f.Int32));
        var target = Pair(100, Pair(110, Local("first", f.Int32), ordinaryTarget), branchTarget);

        AssertRefusals(target, value, refusedOffsets);
    }

    [Fact]
    public void AConvertedNestedLiteralIsNotSplitByTheEnclosingDeconstruction()
    {
        var disciplined = Pair(40, new NewExpression(HandBuiltModel.Node(41), f.Token, [], null, [], []), Number(42));
        var packed = HandBuiltModel.Class("Packed");
        var cast = HandBuiltModel.Conversion(packed, disciplined.Type, packed);
        var converted = new ImplicitConversionExpression(disciplined.Node, disciplined, packed,
            [new ConversionFunction(cast, disciplined.Type, packed)]);
        var value = Pair(1, Number(11), converted);
        var target = Pair(100, Local("number", f.Int32), Local("packed", packed));

        AssertRefusals(target, value, [40]);
    }

    private void AssertRefusals(TupleLiteralExpression target, TupleLiteralExpression value, int[] expected)
    {
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type);
        var body = HandBuiltModel.Block(new ExpressionStatement(assignment));

        var findings = f.Model.Analyze(new TupleDisciplineAnalyzer(), body);

        Assert.All(findings, finding => Assert.Equal("MIST0567", finding.Number.Value));
        Assert.Equal(expected, findings.Select(finding => Assert.IsType<SourceRange>(finding.Location).Offset).Order());
    }

    private LiteralExpression Number(int offset)
    {
        return HandBuiltModel.Literal(f.Int32, 1, offset);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static TupleLiteralExpression Pair(int offset, Expression first, Expression second)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(offset), [first, second], [null, null],
            new TupleType([first.Type, second.Type]));
    }
}