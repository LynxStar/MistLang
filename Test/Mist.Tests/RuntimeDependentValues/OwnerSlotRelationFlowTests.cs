using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A method slot whose <c>where</c> bounds it by its owner's slot <c>Capacity</c>, closed at a call whose owner is
/// closed with a run-time value, judged by the refinement analyzer over hand-built bodies with the call's substitution
/// recorded as the binder records it (runtime-dependent-values Requirements 4.1, 8.1 and 8.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnerSlotRelationFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType buffer;
    private readonly TypeParameter capacity;
    private readonly TypeParameter sourceSize;
    private readonly Method fromSource;
    private readonly LocalVariable c;

    public OwnerSlotRelationFlowTests()
    {
        buffer = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Buffer<>"), "Capacity", slots.Int);
        capacity = buffer.TypeParametersList[0];
        fromSource = new Method("FromSource", slots.Int, [], new MemberModifiers());
        sourceSize = new TypeParameter("SourceSize", 0, buffer.Scope, buffer) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = fromSource };
        fromSource.TypeParametersList.Add(sourceSize);
        sourceSize.RefinementNode = HandBuiltModel.Node();
        sourceSize.Refinement = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), capacity));
        c = new LocalVariable("c", slots.Int);
    }

    private InvocationExpression Call(Expression receiver, IMistType size, params SlotCapture[] captures)
    {
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, fromSource.Name, slots.Int), [], slots.Int, fromSource, [])
        {
            Captures = captures,
        };

        var substitution = TypeSubstitution.Empty.With(capacity, OwnerOf(receiver)).With(sourceSize, size);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordMethod(fromSource, [size], substitution, call.Node);
        return call;
    }

    private static IMistType OwnerOf(Expression receiver)
    {
        return receiver switch
        {
            TypeReferenceExpression { ReferencedType: ConstructedType { TypeArguments: [var held] } } => held,
            _ => throw new ArgumentException("The receiver names no owner closing.", nameof(receiver)),
        };
    }

    private IReadOnlyList<Diagnostic> Analyze(Expression condition, params Statement[] body)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.If(condition, body)));
    }

    private Expression Compare(LocalVariable local, BinaryOperatorKind kind, long bound)
    {
        return slots.Refinements.Binary(HandBuiltRefinements.Read(local), kind, slots.Refinements.Literal(bound), slots.Refinements.Bool);
    }

    private TypeReferenceExpression Stated(SlotCapture held)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(buffer, held.Value));
    }

    [Fact]
    public void AConstantMethodSlotIsJudgedAtTheCaptureOfTheStatedOwnersRunTimeSlot()
    {
        IReadOnlyList<Diagnostic> fourInto(Expression condition)
        {
            var held = slots.Capture(c);
            return Analyze(condition, HandBuiltRefinements.Evaluate(Call(Stated(held), slots.Literal(4), held)));
        }

        var refused = Assert.Single(fourInto(Compare(c, BinaryOperatorKind.GreaterThanOrEqual, 0)));
        Assert.Equal("MIST0278", refused.Number.Value);
        Assert.Contains("Dependent type argument '4' does not satisfy '<= Capacity' on parameter 'SourceSize'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(fourInto(Compare(c, BinaryOperatorKind.GreaterThanOrEqual, 4)));
    }

    [Fact]
    public void ACapturedMethodSlotReadsTheOwnersRunTimeSlotFromTheCallsClosing()
    {
        var n = new LocalVariable("n", slots.Int);
        IReadOnlyList<Diagnostic> grown(Expression condition)
        {
            var held = slots.Capture(c);
            var size = slots.Capture(n, InstanceSlotRead.Contract(sourceSize));
            return Analyze(condition, HandBuiltRefinements.Evaluate(Call(Stated(held), size.Value, held, size)));
        }

        var sized = slots.Refinements.And(Compare(n, BinaryOperatorKind.GreaterThanOrEqual, 0), Compare(c, BinaryOperatorKind.GreaterThanOrEqual, 0));
        Assert.Empty(grown(slots.Refinements.And(sized, slots.Refinements.Binary(
            HandBuiltRefinements.Read(n), BinaryOperatorKind.LessThanOrEqual, HandBuiltRefinements.Read(c), slots.Refinements.Bool))));

        var refused = Assert.Single(grown(sized));
        Assert.Equal("MIST0272", refused.Number.Value);
        Assert.Contains("'<= Capacity' (fails when n >= c + 1", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACapturedMethodSlotReadsTheSlotACreatedReceiverCapturesBeforeTheCallsOwnCaptures()
    {
        var n = new LocalVariable("n", slots.Int);
        IReadOnlyList<Diagnostic> grown(Expression condition)
        {
            var held = slots.Capture(c);
            var size = slots.Capture(n, InstanceSlotRead.Contract(sourceSize));
            var created = new NewExpression(HandBuiltModel.Node(), slots.Closed(buffer, held.Value), [], null, [], []) { Captures = [held] };
            var call = new InvocationExpression(
                HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), created, fromSource.Name, slots.Int), [], slots.Int, fromSource, [])
            {
                Captures = [size],
            };
            slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordMethod(
                fromSource, [size.Value], TypeSubstitution.Empty.With(capacity, held.Value).With(sourceSize, size.Value), call.Node);

            return Analyze(condition, HandBuiltRefinements.Evaluate(call));
        }

        var sized = slots.Refinements.And(Compare(n, BinaryOperatorKind.GreaterThanOrEqual, 0), Compare(c, BinaryOperatorKind.GreaterThanOrEqual, 0));
        Assert.Empty(grown(slots.Refinements.And(sized, slots.Refinements.Binary(
            HandBuiltRefinements.Read(n), BinaryOperatorKind.LessThanOrEqual, HandBuiltRefinements.Read(c), slots.Refinements.Bool))));
        Assert.Contains("'<= Capacity' (fails when n >= c + 1", Assert.Single(grown(sized)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AConstantMethodSlotIsJudgedAgainstAnInstanceReceiversOwnSlotOnceTheReceiverIsEvaluated()
    {
        var b = new LocalVariable("b", slots.Closed(buffer, slots.Int));
        IReadOnlyList<Diagnostic> fourInto(Expression condition)
        {
            var held = slots.Capture(c);
            var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(buffer, held.Value), [], null, [], []) { Captures = [held] };
            var receiver = HandBuiltRefinements.Read(b);
            var own = new SlotCapture(
                "b.Capacity", slots.Int, slots.Int, new MemberAccessExpression(HandBuiltModel.Node(), receiver, capacity.Name, slots.Int, member: new TypeResult(capacity)), 99);
            var call = new InvocationExpression(
                HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, fromSource.Name, slots.Int), [], slots.Int, fromSource, []);
            slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordMethod(
                fromSource, [slots.Literal(4)], TypeSubstitution.Empty.With(capacity, own.Value).With(sourceSize, slots.Literal(4)), call.Node);

            return Analyze(condition, HandBuiltSlots.Declare(b, creation, held), HandBuiltRefinements.Evaluate(call));
        }

        var refused = Assert.Single(fourInto(Compare(c, BinaryOperatorKind.GreaterThanOrEqual, 0)));
        Assert.Equal("MIST0278", refused.Number.Value);
        Assert.Contains("'<= Capacity' on parameter 'SourceSize'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(fourInto(Compare(c, BinaryOperatorKind.GreaterThanOrEqual, 4)));
    }
}