using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class AbstractClosingCallFlowTests
{
    [Fact]
    public void AnImplicitCallInADefaultRefusesTheCalleeAndKeepsTheArgumentIndependent()
    {
        var slots = new HandBuiltSlots();
        var baseType = HandBuiltSlots.Generic(new AbstractType("IBase<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var derived = new AbstractType("IBoth", "Probe", new Scope(null), null, null);
        derived.BaseAbstractTypes.AddRange([slots.Closed(baseType, slots.Literal(1)), slots.Closed(baseType, slots.Literal(2))]);
        var take = new Method("Take", slots.Refinements.Built.Type("Void"), [new Parameter("a", slots.ArrayOf(baseType.TypeParametersList[0]))], default)
        {
            DeclaringType = baseType,
            Body = HandBuiltModel.Block(),
        };
        baseType.MethodsList.Add(take);
        var node = HandBuiltModel.Node();
        var argument = HandBuiltRefinements.Local(slots.ArrayOf(slots.Literal(1)), "values");
        var callee = new MethodReferenceExpression(node, take);
        var call = new InvocationExpression(node, callee, [argument], take.ReturnType, take, [slots.ArrayOf(slots.Literal(2))]);
        var analyzer = new AbstractDefaultCallAnalyzer();
        var diagnostics = new DiagnosticBag();
        var context = new HandBuiltModel().Context(analyzer, diagnostics, root: call, owner: derived);

        analyzer.Analyze(context);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(ProgramModelDiagnostics.AbstractClosingAmbiguous.Number, refusal.Number);
        Assert.Equal("'IBoth' converts to 'IBase<N>' through more than one of its closings: 'IBase<1>', 'IBase<2>'.", refusal.Message);
        Assert.True(context.HasFailure(call));
        Assert.False(context.HasFailure(argument));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotBorrowChecksTheSelectedParameterOnlyWhenTheCalleeCanBeUsed(bool refused)
    {
        var slots = new HandBuiltSlots();
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        var first = slots.Closed(box, slots.Literal(1));
        var second = slots.Closed(box, slots.Literal(2));
        var parameter = new Parameter("p", first, new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref));
        var take = new Method("Take", slots.Refinements.Built.Type("Void"), [parameter], default);
        var node = HandBuiltModel.Node();
        var callee = new MethodReferenceExpression(node, take);
        var argument = HandBuiltRefinements.Local(second, "box");
        var call = new InvocationExpression(node, callee, [argument], take.ReturnType, take, [first]) { WrittenRef = [true] };
        var failures = new ExpressionFailures();
        if(refused)
        {
            failures.Record(callee);
        }

        var analyzer = new AssignabilityAnalyzer();
        var diagnostics = new DiagnosticBag();
        var context = new HandBuiltModel().Context(analyzer, diagnostics, root: call, failures: failures);

        analyzer.Analyze(context);

        Assert.Equal(!refused, diagnostics.ToImmutableArray().Any(diagnostic => diagnostic.Number == ProgramAnalysisDiagnostics.SlotBorrowTypeDiffers.Number));
        Assert.False(context.HasFailure(argument));
    }
}