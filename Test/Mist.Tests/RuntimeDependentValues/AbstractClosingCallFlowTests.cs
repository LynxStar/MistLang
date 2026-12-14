using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnlyAnUnselectedDefaultClosingReportsTheMainAmbiguity(bool methodGroup, bool selected)
    {
        var slots = new HandBuiltSlots();
        var definition = HandBuiltSlots.Generic(new AbstractType("IBase<,>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var element = new TypeParameter("T", 1, definition.Scope, definition);
        definition.TypeParametersList.Add(element);
        var first = slots.Closed(definition, slots.Literal(1), slots.Int);
        var second = slots.Closed(definition, slots.Literal(2), selected ? slots.Refinements.String : slots.Int);
        var concrete = HandBuiltModel.Class("Both");
        concrete.BaseAbstractTypes.AddRange([first, second]);
        var method = new Method("Read", slots.Int, [new Parameter("value", element)], default)
        {
            DeclaringType = definition,
            Body = HandBuiltModel.Block(),
        };
        definition.MethodsList.Add(method);
        var node = HandBuiltModel.Node();
        var receiver = HandBuiltRefinements.Local(concrete);
        var access = new MemberAccessExpression(node, receiver, method.Name, slots.Int, []);
        var closing = selected ? first : null;
        Expression result = methodGroup
            ? new FunctionReferenceExpression(node, receiver, method, new FunctionType([slots.Int], slots.Int)) { DefaultClosing = closing }
            : new InvocationExpression(node, access, [HandBuiltModel.Literal(slots.Int, 7L)], slots.Int, method, [slots.Int]) { DefaultClosing = closing };
        var qualified = new QualifiedMemberAnalyzer();
        var analyzer = new AbstractDefaultCallAnalyzer();
        var diagnostics = new DiagnosticBag();
        var failures = new ExpressionFailures();
        var model = slots.Refinements.Built;

        qualified.Analyze(model.Context(qualified, diagnostics, root: result, failures: failures));
        analyzer.Analyze(model.Context(analyzer, diagnostics, root: result, failures: failures));

        if(selected)
        {
            Assert.Empty(diagnostics.Admitted);
        }
        else
        {
            Assert.Equal(ProgramAnalysisDiagnostics.AmbiguousClosingCall.Number, Assert.Single(diagnostics.Admitted).Number);
            Assert.True(failures.Of(result));
        }
    }

    [Theory]
    [InlineData(true, "MIST0631")]
    [InlineData(false, "MIST0200")]
    public void AnOperatorChecksAnIndexedReturnOnlyWhenTheCallCanBeUsed(bool ambiguous, string expected)
    {
        var slots = new HandBuiltSlots();
        var model = slots.Refinements.Built;
        var boolean = model.Type("Boolean");
        var call = ReadFromAbstract(slots, slots.Closed(slots.Array, boolean, slots.Literal(2)), ambiguous);
        var local = new LocalVariable("items", call.Type) { FailureSource = call };
        var index = new IndexExpression(HandBuiltModel.Node(20), HandBuiltRefinements.Read(local), slots.Refinements.Literal(0), boolean);
        var operand = slots.Refinements.Literal(1);
        var dependent = new BinaryExpression(HandBuiltModel.Node(30), index, BinaryOperatorKind.Subtract, operand, ErrorType.Instance);
        var independent = new BinaryExpression(HandBuiltModel.Node(40), HandBuiltModel.Literal(boolean), BinaryOperatorKind.Subtract, operand, ErrorType.Instance);
        var root = HandBuiltModel.Block(new LocalDeclarationStatement(local, call), new ExpressionStatement(dependent), new ExpressionStatement(independent));
        var diagnostics = new DiagnosticBag();
        var failures = new ExpressionFailures();
        var closing = new AbstractDefaultCallAnalyzer();
        var operators = new OperatorAnalyzer();

        closing.Analyze(model.Context(closing, diagnostics, root, failures: failures));
        operators.Analyze(model.Context(operators, diagnostics, root, failures: failures));

        Assert.Equal([expected, "MIST0200"], diagnostics.ToImmutableArray().Select(d => d.Number.Value));
        Assert.True(failures.Of(independent));
    }

    [Theory]
    [InlineData(true, "MIST0631")]
    [InlineData(false, "MIST0301")]
    public void ADeferredMemberFailureReportsOnlyWhenThereIsNoClosingRefusal(bool ambiguous, string expected)
    {
        var slots = new HandBuiltSlots();
        var model = slots.Refinements.Built;
        var call = ReadFromAbstract(slots, HandBuiltModel.Class("Right"), ambiguous);
        var node = HandBuiltModel.Node(30);
        var diagnostics = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        var pending = diagnostics.Withhold(() => diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnresolvedMember, node, null,
            DiagnosticSnapshot.Type(call.Type), new NameValue("Only")));
        pending.Discard();
        var independent = new ErrorExpression(HandBuiltModel.Node(25));
        var root = new ErrorExpression(node, [call, independent], Assert.Single(pending.Occurrences), fallbackInputs: [call]);
        var failures = new ExpressionFailures();
        var closing = new AbstractDefaultCallAnalyzer();
        var fallback = new FailedExpressionAnalyzer();

        closing.Analyze(model.Context(closing, diagnostics, root, failures: failures));
        fallback.Analyze(model.Context(fallback, diagnostics, root, failures: failures));

        Assert.Equal(expected, Assert.Single(diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(true, "MIST0631")]
    [InlineData(false, "MIST0355")]
    public void ADeferredCountFailureDependsOnTheReceiverAndKeepsOffsetErrors(bool ambiguous, string expected)
    {
        var slots = new HandBuiltSlots();
        var model = slots.Refinements.Built;
        var call = ReadFromAbstract(slots, HandBuiltModel.Class("Right"), ambiguous);
        var offset = new BinaryExpression(HandBuiltModel.Node(20), HandBuiltModel.Literal(model.Type("Boolean")),
            BinaryOperatorKind.Subtract, slots.Refinements.Literal(1), ErrorType.Instance);
        var index = new UnaryExpression(HandBuiltModel.Node(25), UnaryOperatorKind.FromEnd, offset, model.Type("Index"));
        var node = HandBuiltModel.Node(30);
        var diagnostics = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        var pending = diagnostics.Withhold(() => diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ReceiverNotCountable, node, null,
            DiagnosticSnapshot.Type(call.Type)));
        pending.Discard();
        var root = new ErrorExpression(node, [call, index], Assert.Single(pending.Occurrences), fallbackInputs: [call]);
        var failures = new ExpressionFailures();
        var closing = new AbstractDefaultCallAnalyzer();
        var operators = new OperatorAnalyzer();
        var fallback = new FailedExpressionAnalyzer();

        closing.Analyze(model.Context(closing, diagnostics, root, failures: failures));
        operators.Analyze(model.Context(operators, diagnostics, root, failures: failures));
        fallback.Analyze(model.Context(fallback, diagnostics, root, failures: failures));

        Assert.Equal(["MIST0200", expected], diagnostics.ToImmutableArray().Select(d => d.Number.Value).Order());
    }

    private static InvocationExpression ReadFromAbstract(HandBuiltSlots slots, IMistType returnType, bool ambiguous)
    {
        var definition = HandBuiltSlots.Generic(new AbstractType("IBase<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var first = slots.Closed(definition, slots.Literal(1));
        var second = slots.Closed(definition, slots.Literal(2));
        var both = new AbstractType("IBoth", "Probe", new Scope(null), null, null);
        both.BaseAbstractTypes.AddRange([first, second]);
        var read = new Method("Read", returnType, [], default) { DeclaringType = definition, Body = HandBuiltModel.Block() };
        definition.MethodsList.Add(read);
        var receiver = HandBuiltModel.Literal(ambiguous ? both : second);
        var node = HandBuiltModel.Node(10);
        var group = new MethodGroupExpression(node, receiver, read.Name, [read], second);
        return new InvocationExpression(node, group, [], returnType, read, []);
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