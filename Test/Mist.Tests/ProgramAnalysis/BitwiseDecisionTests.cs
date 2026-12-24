using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class BitwiseDecisionTests
{
    [Theory]
    [InlineData("Byte", 8)]
    [InlineData("SByte", 8)]
    [InlineData("Int16", 16)]
    [InlineData("UInt16", 16)]
    [InlineData("Char", 16)]
    [InlineData("Int32", 32)]
    [InlineData("UInt32", 32)]
    [InlineData("Int64", 64)]
    [InlineData("UInt64", 64)]
    public void ShiftsHaveTheLeftWidthAndRefuseMaskedCounts(string name, int width)
    {
        var type = new HandBuiltModel().Type(name);
        Assert.Equal(width, BitwiseOperators.Width(type));
        Assert.Null(BitwiseOperators.Fold(type, BinaryOperatorKind.LeftShift, 1, width));
        Assert.Null(BitwiseOperators.Fold(type, BinaryOperatorKind.RightShift, 1, -1));
        _ = Assert.NotNull(BitwiseOperators.Fold(type, BinaryOperatorKind.LeftShift, 1, width - 1));
    }

    [Theory]
    [InlineData("Boolean")]
    [InlineData("Double")]
    [InlineData("Single")]
    [InlineData("Decimal")]
    [InlineData("String")]
    public void NonIntegralTypesHaveNoBitwiseOperators(string name)
    {
        var model = new HandBuiltModel();
        var type = model.Type(name);
        foreach(var kind in new[] { BinaryOperatorKind.BitwiseAnd, BinaryOperatorKind.BitwiseOr, BinaryOperatorKind.ExclusiveOr, BinaryOperatorKind.LeftShift, BinaryOperatorKind.RightShift })
        {
            Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, OperatorDecision.Binary(kind, type, model.Type("Int32"), known => model.Type(known.Name)));
        }

        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable, OperatorDecision.Unary(UnaryOperatorKind.BitwiseNot, type));
    }

    [Fact]
    public void EnumsAreRefusedWithAPackedRemedy()
    {
        var model = new HandBuiltModel();
        var type = new EnumType("Mode", "Test", null, null, null) { UnderlyingType = model.Type("Int32") };
        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.BitwiseOr, type, type, known => model.Type(known.Name)));
        Assert.NotNull(OperatorDecision.Remedy(BinaryOperatorKind.BitwiseOr, type, type, model.Interner).Value);
        Assert.Null(OperatorAdmissibility.UnaryResultType(UnaryOperatorKind.BitwiseNot, type));
    }

    [Theory]
    [InlineData("Byte", 255L, 1, 127L)]
    [InlineData("SByte", -128L, 1, -64L)]
    [InlineData("UInt32", 2147483648L, 31, 1L)]
    [InlineData("Int32", -8L, 2, -2L)]
    public void FoldingDropsBitsAndKeepsTheSignedness(string name, long value, int count, long expectedRight)
    {
        var type = new HandBuiltModel().Type(name);
        Assert.Equal((Int128?)expectedRight, BitwiseOperators.Fold(type, BinaryOperatorKind.RightShift, value, count));
        if(name == "Byte")
        {
            Assert.Equal((Int128?)254, BitwiseOperators.Fold(type, BinaryOperatorKind.LeftShift, value, count));
        }
    }

    [Fact]
    public void FullUnsignedConstantsKeepTheirHighBit()
    {
        var type = new HandBuiltModel().Type("UInt64");
        Assert.Equal((Int128?)ulong.MaxValue, BitwiseOperators.Fold(type, BinaryOperatorKind.BitwiseOr, (Int128)1 << 63, long.MaxValue));
        Assert.Equal((Int128?)1, BitwiseOperators.Fold(type, BinaryOperatorKind.RightShift, ulong.MaxValue, 63));
    }

    [Fact]
    public void OnlyMasksAndNonnegativeRightShiftsPromiseRanges()
    {
        var unbounded = new IntegralInterval(null, null);
        var bounded = new IntegralInterval(0, 7);
        Assert.Equal(bounded, FactReading.BitwiseRange(BinaryOperatorKind.BitwiseAnd, unbounded, bounded));
        Assert.Equal(bounded, FactReading.BitwiseRange(BinaryOperatorKind.BitwiseAnd, bounded, unbounded));
        Assert.Equal(new IntegralInterval(0, 3), FactReading.BitwiseRange(BinaryOperatorKind.RightShift, bounded, new IntegralInterval(1, 1)));
        Assert.Null(FactReading.BitwiseRange(BinaryOperatorKind.RightShift, new IntegralInterval(-1, 7), new IntegralInterval(1, 1)));
        Assert.Null(FactReading.BitwiseRange(BinaryOperatorKind.RightShift, bounded, new IntegralInterval(0, 1)));
        Assert.Null(FactReading.BitwiseRange(BinaryOperatorKind.BitwiseOr, bounded, bounded));
        Assert.Null(FactReading.BitwiseRange(BinaryOperatorKind.ExclusiveOr, bounded, bounded));
        Assert.Null(FactReading.BitwiseRange(BinaryOperatorKind.LeftShift, bounded, new IntegralInterval(1, 1)));
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("open")]
    [InlineData("unknown")]
    [InlineData("union")]
    public void ANonconstantExactBoundIsRefusedBeforeEmission(string kind)
    {
        var h = new HandBuiltRefinements();
        var input = kind switch
        {
            "open" => new TypeParameter("T", 0, new Scope(null), null),
            "unknown" => UnknownType.Instance,
            "union" => new UnionType([h.Int, h.Bool]),
            _ => h.Int,
        };
        var pattern = new ComparisonPattern(HandBuiltModel.Node(), input, ComparisonKind.Equal, HandBuiltRefinements.Local(h.Int)) { IsExactEquality = true };
        Assert.Same(ProgramAnalysisDiagnostics.PatternBoundNotConstant, PatternAnalyzer.ComparisonFinding(pattern, input, h.Built.Interner));
    }

    [Fact]
    public void CatchAllMayFollowFiniteCoverageButNothingMayFollowCatchAll()
    {
        var h = new HandBuiltRefinements();
        Pattern[] covered = [h.Compare(h.Bool, ComparisonKind.Equal, true), h.Compare(h.Bool, ComparisonKind.Equal, false)];
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), h.Bool, null);
        Assert.Null(PatternAnalyzer.ArmFinding(covered, fallback, h.Bool, h.Built.Interner));
        Assert.Same(ProgramAnalysisDiagnostics.SwitchArmUnreachable, PatternAnalyzer.ArmFinding([fallback], fallback, h.Bool, h.Built.Interner));
        Assert.Same(ProgramAnalysisDiagnostics.SwitchArmUnreachable, PatternAnalyzer.ArmFinding(covered, covered[0], h.Bool, h.Built.Interner));
    }
}