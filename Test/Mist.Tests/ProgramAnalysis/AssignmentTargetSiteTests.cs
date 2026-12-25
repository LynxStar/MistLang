using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AssignmentTargetSiteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAssignmentToAValueIsRefusedAtItsTarget(bool coalescing)
    {
        var h = new HandBuiltRefinements();
        var assignment = new AssignmentExpression(HandBuiltModel.Node(3), Abs(h, offset: 37), h.Literal(3L), h.Int, coalescing);

        var diagnostic = Assert.Single(h.Built.Analyze(new PositionAnalyzer(), HandBuiltRefinements.Evaluate(assignment)));

        Assert.Equal("MIST0210", diagnostic.Number.Value);
        Assert.StartsWith("Cannot assign to the result of 'Abs':", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("ints")]
    [InlineData("owned")]
    [InlineData("call")]
    public void ATupleOfExistingLocationsIsRefusedOnlyForItsTarget(string shape)
    {
        var f = new OwnedSlotFragments();
        IMistType element = shape == "ints" ? f.Int32 : f.Engine;
        var ownership = shape == "ints" ? OwnershipKind.Unrestricted : OwnershipKind.Owned;
        var a = Local("a", element, ownership);
        var b = Local("b", element, ownership);
        var pair = Tuple(element, element);
        var target = Literal(pair, Ref(a), Ref(b));
        var make = new Method("Make", pair, [], new MemberModifiers { IsStatic = true }) { ReturnOwnership = OwnershipKind.Owned };
        Expression value = shape == "call" ? Call(make) : Literal(pair, Ref(b), Ref(a));
        Expression initial()
        {
            return shape == "ints" ? HandBuiltModel.Literal(element, 1L) : new NewExpression(HandBuiltModel.Node(), element, [], null, [], []);
        }

        var body = HandBuiltModel.Block(Declare(a, initial()), Declare(b, initial()), Run(Assign(target, value)));
        var owner = f.Counter;
        var member = new Method("Probe", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner, Body = body };
        var diagnostics = new DiagnosticBag();
        var failures = new ExpressionFailures();
        foreach(var analyzer in new IProgramAnalyzer[] { new PositionAnalyzer(), new OwnershipCheckAnalyzer() })
        {
            analyzer.Analyze(f.Model.Context(analyzer, diagnostics, body, f.Types, owner, member, failures: failures));
        }

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0210", diagnostic.Number.Value);
        Assert.StartsWith("Cannot assign to a tuple literal:", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAssignmentToStorageIsNotRefusedForItsTarget()
    {
        var h = new HandBuiltRefinements();
        var assignment = HandBuiltRefinements.Assign(HandBuiltRefinements.Local(h.Int), h.Literal(3L));

        Assert.Empty(h.Built.Analyze(new PositionAnalyzer(), HandBuiltRefinements.Evaluate(assignment)));
    }

    [Fact]
    public void AValueTargetOwesTheValueNoConversion()
    {
        var h = new HandBuiltRefinements();
        var assignment = HandBuiltRefinements.Assign(Abs(h), h.Literal("text", h.String));

        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltRefinements.Evaluate(assignment)));
    }

    [Fact]
    public void AValueTargetOwesTheValueNoProof()
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var next = new InvocationExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(positive), [], positive, new Method("Next", positive, [], default), null);

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(next, h.Literal(-1L)))));
    }

    private static InvocationExpression Abs(HandBuiltRefinements h, int offset = 0)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), HandBuiltModel.Literal(h.Int), [], h.Int, new Method("Abs", h.Int, [], default), null);
    }
}