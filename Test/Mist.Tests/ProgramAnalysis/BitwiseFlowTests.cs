using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class BitwiseFlowTests
{
    [Theory]
    [InlineData("Byte", 7, false)]
    [InlineData("Byte", 8, true)]
    [InlineData("Int16", 15, false)]
    [InlineData("Int16", 16, true)]
    [InlineData("Int32", 31, false)]
    [InlineData("Int32", 32, true)]
    [InlineData("Int64", 63, false)]
    [InlineData("Int64", 64, true)]
    [InlineData("Int32", -1, true)]
    public void ShiftCountsMustFitTheLeftWidth(string name, int count, bool refused)
    {
        var h = new HandBuiltRefinements();
        var type = h.Built.Type(name);
        var shift = new BinaryExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(type), BinaryOperatorKind.LeftShift, h.Literal(count), type);
        var diagnostics = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(shift)));
        if(refused)
        {
            Assert.Equal("MIST0271", Assert.Single(diagnostics).Number.Value);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AVariableCountNeedsProofAndAMaskProvidesIt(bool mask, bool refused)
    {
        var h = new HandBuiltRefinements();
        Expression count = HandBuiltRefinements.Local(h.Int, "count");
        if(mask)
        {
            count = h.Binary(count, BinaryOperatorKind.BitwiseAnd, h.Literal(31), h.Int);
        }

        var shift = h.Binary(HandBuiltRefinements.Local(h.Int), BinaryOperatorKind.RightShift, count, h.Int);
        var diagnostics = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(shift)));
        Assert.Equal(refused, diagnostics.Any());
        if(refused)
        {
            Assert.Equal("MIST0272", Assert.Single(diagnostics).Number.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EitherMaskedOperandProvesTheResultRange(bool reverse)
    {
        var h = new HandBuiltRefinements();
        var input = HandBuiltRefinements.Local(h.Int);
        var mask = h.Literal(7);
        var result = h.Binary(reverse ? mask : input, BinaryOperatorKind.BitwiseAnd, reverse ? input : mask, h.Int);
        var target = h.Between(h.Int, 0, 7);
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Need(result, target))));
    }

    [Fact]
    public void ARefinedNonnegativeValueRightShiftHasTheReducedBound()
    {
        var h = new HandBuiltRefinements();
        var bounded = HandBuiltRefinements.Local(h.Between(h.Int, 0, 15));
        var shifted = new BinaryExpression(HandBuiltModel.Node(), bounded, BinaryOperatorKind.RightShift, h.Literal(2), h.Int);
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Need(shifted, h.Between(h.Int, 0, 3)))));
    }

    [Fact]
    public void AnInvalidRightOperandIsNamedAtItsOwnLocation()
    {
        var h = new HandBuiltRefinements();
        var operation = new BinaryExpression(HandBuiltModel.Node(), h.Literal(1, offset: 1), BinaryOperatorKind.BitwiseAnd,
            h.Literal(true, offset: 37), ErrorType.Instance);
        var diagnostic = Assert.Single(h.Built.Analyze(new OperatorAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(operation))));
        Assert.Equal("MIST0200", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void ACompoundShiftAlsoOwesACountProof()
    {
        var h = new HandBuiltRefinements();
        var local = HandBuiltRefinements.Local(h.Int);
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), local, BinaryOperatorKind.LeftShift, h.Literal(32), h.Int, null, IncrementForm.None)
        {
            TargetRead = local,
            ResultType = h.Int,
        };
        Assert.Equal("MIST0271", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(compound)))).Number.Value);
    }
}