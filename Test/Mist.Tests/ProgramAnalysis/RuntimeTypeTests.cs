using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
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

        Assert.Same(outer, new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(outer, UnknownType.Instance));
        Assert.Null(new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(pair, UnknownType.Instance));
        Assert.Null(new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(inner, UnknownType.Instance));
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AsChecksAnInnerLengthOnlyWhenItTestsTheValue(bool narrows)
    {
        var target = slots.Closed(slots.Array, slots.ArrayOf(slots.Literal(3)), slots.Literal(2));
        var input = HandBuiltRefinements.Local(narrows ? UnknownType.Instance : target);
        var converted = new AsExpression(HandBuiltModel.Node(5), input, target,
            narrows ? AsConversionKind.Narrowing : AsConversionKind.Identity, null, target);
        var diagnostics = slots.Refinements.Built.Analyze(new RuntimeTypeAnalyzer(), converted);

        Assert.Equal(narrows ? ["MIST0013"] : Array.Empty<string>(), diagnostics.Select(finding => finding.Number.Value));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EachUnionEntryThatCanPassMustEstablishTheGenericArgumentLength()
    {
        var list = HandBuiltModel.Class("List<>");
        var parameter = DeclarationFragments.Parameter(list, list.Scope, "T");
        var sequence = new AbstractType("Sequence<>", "Probe", new(null), null, null);
        _ = DeclarationFragments.Parameter(sequence, sequence.Scope, "T");
        list.BaseAbstractTypes.Add(slots.Closed(sequence, parameter));
        var four = slots.ArrayOf(slots.Literal(4));
        var target = slots.Closed(list, four);
        var exact = slots.Closed(sequence, four);
        var unsized = slots.Closed(list, slots.ArrayOf(new UnknownValueType(slots.Int)));
        var other = slots.Closed(sequence, slots.Refinements.String);

        Assert.Same(target, new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(target, new UnionType([exact, unsized])));
        Assert.Null(new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(target, new UnionType([exact, other])));
        Assert.Null(new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(target, new UnionType([exact, slots.Refinements.String])));
        Assert.Null(new UnobservedLengths(slots.Refinements.Built.Interner.Emitted).Find(exact, target));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void APositionalTestCanReadAnAlreadyKnownLengthButCannotInferItFromAnErasedArgument(bool known)
    {
        var list = HandBuiltModel.Class("List<>");
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
        var target = slots.Closed(list, slots.ArrayOf(slots.Literal(3)));
        var pair = new TupleType([target, slots.Int]);
        var pattern = new TuplePattern(HandBuiltModel.Node(7),
            [new TypeTestPattern(HandBuiltModel.Node(9), target, null), new CatchAllPattern(HandBuiltModel.Node(12), slots.Int, null)],
            pair, known ? null : pair, null);
        var value = HandBuiltRefinements.Local(known ? pair : UnknownType.Instance);
        var test = new IsPatternExpression(HandBuiltModel.Node(), value, pattern, slots.Refinements.Bool);
        var diagnostics = slots.Refinements.Built.Analyze(new RuntimeTypeAnalyzer(), test);

        if(known)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            var finding = Assert.Single(diagnostics);
            Assert.Equal(BackendDiagnostics.UnsupportedSizedElementTest.Number, finding.Number);
            Assert.Equal(7, Assert.IsType<SourceRange>(finding.Location).Offset);
        }
    }
}