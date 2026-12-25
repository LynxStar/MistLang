using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class BitwiseEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompleteBooleanCoverageRetainsTheFallbackThroughNonconstantGuards(bool binding)
    {
        var h = new HandBuiltRefinements();
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), h.Bool, binding ? new LocalVariable("other", h.Bool) : null);
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Bool, "flag"),
            [new(HandBuiltModel.Node(), h.Compare(h.Bool, ComparisonKind.Equal, true), null, h.Literal(1)),
             new(HandBuiltModel.Node(), h.Compare(h.Bool, ComparisonKind.Equal, false), null, h.Literal(2)),
             new(HandBuiltModel.Node(), fallback, null, h.Literal(3))], h.Int);
        var rendered = BodyEmitter.Render(choice, new DiagnosticBag());
        Assert.Contains("true when new bool?(true).GetValueOrDefault() => 1", rendered, StringComparison.Ordinal);
        Assert.Contains("false when new bool?(true).GetValueOrDefault() => 2", rendered, StringComparison.Ordinal);
        Assert.Contains(binding ? "var other => 3" : "var _ => 3", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void AReachableFallbackNeedsNoAdditionalGuard()
    {
        var h = new HandBuiltRefinements();
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Bool, "flag"),
            [new(HandBuiltModel.Node(), h.Compare(h.Bool, ComparisonKind.Equal, true), null, h.Literal(1)),
             new(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), h.Bool, null), null, h.Literal(2))], h.Int);
        Assert.Equal("flag switch { true => 1, var _ => 2 }", BodyEmitter.Render(choice, new DiagnosticBag()));
    }

    [Fact]
    public void AReferenceTypeArmLeavesCSharpItsNullFallback()
    {
        var h = new HandBuiltRefinements();
        var type = HandBuiltModel.Class("Reference");
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(type, "value"),
            [new(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), type, null), null, h.Literal(1)),
             new(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, h.Literal(2))], h.Int);
        Assert.DoesNotContain("new bool?", BodyEmitter.Render(choice, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AByteComplementAndShiftKeepExplicitWidths()
    {
        var h = new HandBuiltRefinements();
        var type = h.Built.Type("Byte");
        var operand = HandBuiltRefinements.Local(type, "b");
        var complement = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.BitwiseNot, operand, type);
        var shifted = new BinaryExpression(HandBuiltModel.Node(), operand, BinaryOperatorKind.LeftShift, h.Literal(1), type);
        Assert.Equal("unchecked((byte)(~(b)))", BodyEmitter.Render(complement, new DiagnosticBag()));
        Assert.Equal("unchecked((byte)(((byte)(b)) << ((int)(1))))", BodyEmitter.Render(shifted, new DiagnosticBag()));
    }
}