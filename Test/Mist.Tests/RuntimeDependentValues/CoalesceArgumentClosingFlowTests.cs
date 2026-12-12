using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class CoalesceArgumentClosingFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType window;
    private readonly TypeParameter size;
    private readonly Method accept;
    private readonly Method read;

    public CoalesceArgumentClosingFlowTests()
    {
        window = HandBuiltSlots.Generic(HandBuiltModel.Class("Window<>"), "N", slots.ZeroOrPositive);
        size = window.TypeParametersList[0];
        accept = new Method("Accept", slots.Int, [new Parameter("value", slots.ArrayOf(size))], new MemberModifiers()) { DeclaringType = window };
        read = new Method("Read", slots.ArrayOf(size), [], new MemberModifiers()) { DeclaringType = window };
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EachResultMeetsTheReceiversSlot(bool present, bool fromLocal)
    {
        Assert.Empty(Analyze(present, fromLocal));
    }

    [Theory]
    [InlineData(true, "left")]
    [InlineData(false, "right")]
    public void AnOperandWithAnUnrelatedLengthIsRefused(bool present, string side)
    {
        var failure = Assert.Single(Analyze(present, fromLocal: side == "right", unrelated: side));
        Assert.Equal("MIST0626", failure.Number.Value);
        Assert.Contains("'int[m]' is not proven to be 'int[window.N]'", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsentInitializerDoesNotExcuseAnUnrelatedValueWrittenOnOneBranch()
    {
        var failure = Assert.Single(Analyze(present: false, fromLocal: false, unrelated: "left", replaceOnBranch: true));
        Assert.Equal("MIST0626", failure.Number.Value);
    }

    private IReadOnlyList<Diagnostic> Analyze(bool present, bool fromLocal, string? unrelated = null, bool replaceOnBranch = false)
    {
        var n = new LocalVariable("n", slots.ZeroOrPositive);
        var m = new LocalVariable("m", slots.ZeroOrPositive);
        var held = slots.Capture(n);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(window, held.Value), [], null, [], []) { Captures = [held] };
        var receiver = new LocalVariable("window", creation.Type);

        var length = slots.Capture(unrelated == "left" ? m : n);
        var payload = slots.ArrayOf(length.Value);
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([payload, slots.Refinements.Built.Type("Void")]);
        var maybe = new LocalVariable("maybe", optional);
        Expression initial = present ? slots.Create(length) : new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var body = new List<Statement> { HandBuiltSlots.Declare(receiver, creation), HandBuiltSlots.Declare(maybe, initial, length) };

        if(replaceOnBranch)
        {
            var condition = HandBuiltRefinements.Local(slots.Refinements.Bool, "replace");
            var assigned = new AssignmentExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(maybe), slots.Create(slots.Capture(m)), optional, isCoalescing: false);
            body.Add(HandBuiltRefinements.If(condition, HandBuiltRefinements.Evaluate(assigned)));
        }

        var reading = HandBuiltRefinements.Read(receiver);
        var returned = ReceiverSlot(reading, 100);
        var result = slots.ArrayOf(returned.Value);
        Expression fallback = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), reading, read.Name, result) { Captures = [returned] }, [], result, read, []);
        if(fromLocal)
        {
            var fallbackLength = slots.Capture(unrelated == "right" ? m : n);
            if(unrelated == "right")
            {
                fallback = slots.Create(fallbackLength);
            }

            var local = new LocalVariable("fallback", slots.ArrayOf(fallbackLength.Value));
            body.Add(HandBuiltSlots.Declare(local, fallback, fallbackLength));
            fallback = HandBuiltRefinements.Read(local);
        }

        var accepting = HandBuiltRefinements.Read(receiver);
        var target = ReceiverSlot(accepting, 101);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), accepting, accept.Name, slots.Int) { Captures = [target] };
        var argument = new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(maybe), fallback, payload);
        body.Add(HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [argument], slots.Int, accept, [slots.ArrayOf(target.Value)])));
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block([.. body]));
    }

    private SlotCapture ReceiverSlot(Expression receiver, int position)
    {
        var slot = new MemberAccessExpression(HandBuiltModel.Node(), receiver, size.Name, slots.Int, member: new TypeResult(size));
        return new SlotCapture("window.N", slots.ZeroOrPositive, slots.Int, slot, position);
    }
}