using System.Numerics;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// What Stage 5 hands the backend for a test written with a capture (runtime-dependent-values design, <em>A refinement
/// visible at run time</em>): the refinement the facts prove where the test is written, over hand-built bodies the
/// refinement rule solves.
/// </summary>
[Trait("Tier", "2")]
public sealed class TestedRefinementHandoffTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly TypeParameter capacity;
    private readonly LocalVariable n;
    private readonly LocalVariable x;

    public TestedRefinementHandoffTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        n = new LocalVariable("n", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
        x = new LocalVariable("x", UnknownType.Instance);
    }

    [Fact]
    public void OutsideAGuardTheTestIsHandedTheWholeRefinementOfTheName()
    {
        var (test, capture) = Test(n);

        Assert.Equal(Values((11, 29)), Handed(capture, HandBuiltRefinements.Evaluate(test)));
    }

    [Fact]
    public void InsideAGuardTheTestIsHandedWhatTheGuardProves()
    {
        var (test, capture) = Test(n);
        var guard = slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, slots.Refinements.Literal(15L));

        Assert.Equal(Values((15, 15)), Handed(capture, HandBuiltRefinements.If(guard, HandBuiltRefinements.Evaluate(test))));
    }

    [Fact]
    public void AnIncrementInsideTheGuardsOperandGivesTheTestItsValue()
    {
        var (test, capture) = Test(n);
        var i = new LocalVariable("i", slots.Int);
        var m = new LocalVariable("m", slots.Int);
        var increment = new CompoundAssignmentExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(i), BinaryOperatorKind.Add,
            slots.Refinements.Literal(1L), slots.Int, null, IncrementForm.Prefix);
        var guard = slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(m));

        Assert.Equal(Values((15, 15)), Handed(capture,
            new LocalDeclarationStatement(i, slots.Refinements.Literal(14L)),
            new LocalDeclarationStatement(m, increment),
            HandBuiltRefinements.If(guard, HandBuiltRefinements.Evaluate(test))));
    }

    [Fact]
    public void ABodyThatOwesNoProofStillHandsItsTestTheRefinement()
    {
        var seven = new LocalVariable("k", slots.Int);
        var (test, capture) = Test(seven);

        Assert.Equal(Values((7, 7)), Handed(capture,
            new LocalDeclarationStatement(seven, slots.Refinements.Literal(7L)),
            HandBuiltRefinements.Evaluate(test)));
    }

    [Fact]
    public void AFieldReadThroughAStructLocalHandsTheCaptureItOwnsTheRefinement()
    {
        var holder = HandBuiltModel.Struct("Holder");
        var capture = slots.Capture(n, slots.Int);
        var field = new Field("f", slots.Closed(ring, capture.Value), OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = holder };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(holder, "r"), "f", field.Type, member: new FieldResult(field, holder, []))
        {
            Captures = [capture],
        };

        Assert.Equal(Values((11, 29)), Handed(capture, HandBuiltRefinements.Evaluate(read)));
    }

    private (IsPatternExpression Test, SlotCapture Capture) Test(LocalVariable name)
    {
        var capture = slots.Capture(name, slots.Int);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), slots.Closed(ring, capture.Value), null) { Captures = [capture] };

        return (new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(x), pattern, slots.Refinements.Bool), capture);
    }

    private IntegralSet? Handed(SlotCapture capture, params Statement[] statements)
    {
        var analyzer = new RefinementAnalyzer();
        var context = slots.Refinements.Built.Context(analyzer, new DiagnosticBag(), HandBuiltModel.Block(statements));
        analyzer.Analyze(context);

        return context.Refinements.Of(capture.Value, capacity);
    }

    private static IntegralSet Values(params (long Low, long High)[] intervals)
    {
        return new IntegralSet(intervals.Select(interval => new IntegralInterval(new BigInteger(interval.Low), new BigInteger(interval.High))));
    }
}