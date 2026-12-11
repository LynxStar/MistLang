using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A closing that fills all three slots of <c>P</c> with run-time values, where the where on the first slot
/// <c>A</c> bounds it by the last slot <c>C</c>. The relation is judged once every capture it names is declared,
/// whichever order the captures are declared in (adhoc-refinement-constraints Requirements 5.2 to 5.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class CaptureOrderRelationFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType triple;
    private readonly Method make;
    private readonly LocalVariable a;
    private readonly LocalVariable b;
    private readonly LocalVariable c;

    public CaptureOrderRelationFlowTests()
    {
        triple = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("P<,,>"), "A", slots.Int);
        foreach(var (name, ordinal) in new[] { ("B", 1), ("C", 2) })
        {
            triple.TypeParametersList.Add(new TypeParameter(name, ordinal, triple.Scope, triple) { IsDependent = true, Domain = (MistType)slots.Int });
        }

        var first = triple.TypeParametersList[0];
        first.RefinementNode = HandBuiltModel.Node();
        first.Refinement = new ConjunctionPattern(HandBuiltModel.Node(), slots.Int, [
            new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(slots.Int, 0L)),
            new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), triple.TypeParametersList[2])),
        ]);
        make = new Method("Make", slots.Int, [], new MemberModifiers { IsStatic = true });
        (a, b, c) = (new LocalVariable("a", slots.Int), new LocalVariable("b", slots.Int), new LocalVariable("c", slots.Int));
    }

    private (SlotCapture[] Declared, IMistType Closed) Captured(int[] order)
    {
        var captures = new[] { a, b, c }.Select((local, ordinal) => slots.Capture(local, InstanceSlotRead.Contract(triple.TypeParametersList[ordinal]))).ToArray();
        return ([.. order.Select(index => captures[index])], slots.Closed(triple, [.. captures.Select(capture => capture.Value)]));
    }

    private IReadOnlyList<Diagnostic> Created(Expression condition, params int[] order)
    {
        var (declared, closed) = Captured(order);
        var creation = new NewExpression(HandBuiltModel.Node(), closed, [], null, [], []) { Captures = declared };

        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.If(condition, HandBuiltRefinements.Evaluate(creation))));
    }

    private IReadOnlyList<Diagnostic> Called(Expression condition, params int[] order)
    {
        var (declared, closed) = Captured(order);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closed), make.Name, slots.Int),
            [], slots.Int, make, [])
        {
            Captures = declared,
        };

        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.If(condition, HandBuiltRefinements.Evaluate(call))));
    }

    private Expression Compare(LocalVariable left, BinaryOperatorKind kind, Expression right)
    {
        return slots.Refinements.Binary(HandBuiltRefinements.Read(left), kind, right, slots.Refinements.Bool);
    }

    private Expression Floor()
    {
        return Compare(a, BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(0L));
    }

    private Expression Related()
    {
        return slots.Refinements.And(Floor(), Compare(a, BinaryOperatorKind.LessThanOrEqual, HandBuiltRefinements.Read(c)));
    }

    public static TheoryData<int[]> Orders => new() { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };

    [Theory]
    [MemberData(nameof(Orders))]
    public void ARelationTheGuardProvesIsAdmittedInEveryOrderTheCapturesAreDeclared(int[] order)
    {
        Assert.Empty(Created(Related(), order));
        Assert.Empty(Called(Related(), order));
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void ARelationNothingProvesIsRefusedOnceInEveryOrderTheCapturesAreDeclared(int[] order)
    {
        foreach(var refused in new[] { Created(Floor(), order), Called(Floor(), order) })
        {
            var only = Assert.Single(refused);
            Assert.Contains("<= C'", only.Message, StringComparison.Ordinal);
            Assert.Contains(Array.IndexOf(order, 0) < Array.IndexOf(order, 2) ? "argument 'a'" : "fails when a >= c + 1", only.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnOwnBoundIsStillJudgedAtItsCaptureWhenItsRelationWaitsForALaterOne()
    {
        var refused = Assert.Single(Created(Compare(a, BinaryOperatorKind.LessThanOrEqual, HandBuiltRefinements.Read(c)), 0, 1, 2));

        Assert.Equal("MIST0272", refused.Number.Value);
        Assert.Contains("'>= 0'", refused.Message, StringComparison.Ordinal);
    }
}