using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class RuntimeTypeTests
{
    private readonly HandBuiltSlots slots = new();

    private CapturedValue Capture()
    {
        return slots.Capture(new LocalVariable("n", slots.Int)).Value;
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AForwardedCaptureReachesTheSlotRegardlessOfOrderOrCycles()
    {
        var first = slots.Dependent("First");
        var next = slots.Dependent("Next");
        var last = slots.Dependent("Last");
        var literal = slots.Dependent("Literal");
        static TypeArgumentClosing use(TypeParameter slot, IMistType argument)
        {
            return new TypeArgumentClosing(slot, argument, HandBuiltModel.Node(), TypeSubstitution.Empty);
        }

        var captured = RuntimeTypeAnalyzer.CapturedParameters(new ScopedConstraintClosures(
            [use(first, Capture()), use(literal, slots.Literal(3))],
            [use(last, next), use(first, last), use(next, first)]));

        Assert.True(captured.SetEquals([first, next, last]));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AForwardedValueNeedsRuntimeStorageOnlyWhenReachedByACapture(bool captured)
    {
        var slot = slots.Dependent("Size");
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var target = slots.Closed(ring, slot);
        var result = RuntimeTypeAnalyzer.CapturedSlot(target, new(() => captured ? [slot] : []));

        Assert.Equal(captured ? "Capacity" : null, result?.Name);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ATypeObjectCannotCarryACapturedValue(bool captured)
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        IMistType argument = captured ? Capture() : slots.Literal(3);
        var value = new TypeLiteralExpression(HandBuiltModel.Node(9), slots.Closed(ring, argument), slots.Refinements.Built.Type("Type"));
        var diagnostics = slots.Refinements.Built.Analyze(new RuntimeTypeAnalyzer(), value);

        if(captured)
        {
            var finding = Assert.Single(diagnostics);
            Assert.Equal(BackendDiagnostics.TypeValueOfValueRoutedClosing.Number, finding.Number);
            Assert.Equal(9, Assert.IsType<SourceRange>(finding.Location).Offset);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheOuterGuardCannotCheckALengthInsideEachTupleElement()
    {
        var inner = slots.ArrayOf(Capture());
        var pair = slots.Refinements.Built.Interner.GetOrCreateTupleType([slots.Int, inner]);
        var outer = slots.Closed(slots.Array, pair, slots.Literal(2));

        Assert.Same(outer, RuntimeTypeAnalyzer.UncheckedSequence(outer));
        Assert.Null(RuntimeTypeAnalyzer.UncheckedSequence(pair));
        Assert.Null(RuntimeTypeAnalyzer.UncheckedSequence(inner));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void TestingAnUnknownSequenceRefusesOnlyAnUnobservedInnerLength(bool sized)
    {
        IMistType length = sized ? slots.Literal(3) : new UnknownValueType(slots.Int);
        var tested = slots.Closed(slots.Array, slots.ArrayOf(length), slots.Literal(2));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(13), tested, null);
        var test = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance), pattern, slots.Refinements.Bool);
        var diagnostics = slots.Refinements.Built.Analyze(new RuntimeTypeAnalyzer(), test);

        if(sized)
        {
            var finding = Assert.Single(diagnostics);
            Assert.Equal(BackendDiagnostics.UnsupportedSizedElementTest.Number, finding.Number);
            Assert.Equal(13, Assert.IsType<SourceRange>(finding.Location).Offset);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }
}
