using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A test against an array closing whose length is known only when the program runs, emitted through the
/// body emitter's pattern chain: the length is compared beside the pattern through the binding, or a
/// temporary where nothing is bound (runtime-dependent-values Requirement 9.2).
/// </summary>
[Trait("Tier", "2")]
public sealed class RuntimeLengthEmissionTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void ATestComparesTheLengthWithTheCapturesKeptRefinementThroughTheBindingOrATemporary()
    {
        var m = slots.Capture(new LocalVariable("m", slots.Int));
        using var kept = ValueRouteProbes.Kept((m, 5, 10));
        var value = HandBuiltRefinements.Local(UnknownType.Instance, "x");
        var tested = slots.ArrayOf(m.Value);

        Assert.Equal("(x is int[] b && b.Length >= 5 && b.Length <= 10)", Emit(ValueRouteProbes.Is(slots, value, ValueRouteProbes.Tested(tested, "b"))));
        Assert.Equal("(x is int[] __e1 && __e1.Length >= 5 && __e1.Length <= 10)", Emit(ValueRouteProbes.Is(slots, value, ValueRouteProbes.Tested(tested, null))));
    }

    [Fact]
    public void ASwitchArmComparesTheLengthInItsGuard()
    {
        var m = slots.Capture(new LocalVariable("m", slots.Int));
        using var kept = ValueRouteProbes.Kept((m, 5, 10));
        var value = HandBuiltRefinements.Local(UnknownType.Instance, "x");

        Assert.Equal(
            "x switch { int[] b when b.Length >= 5 && b.Length <= 10 => 1, var _ => 0 }",
            Emit(ValueRouteProbes.Switch(slots, value, ValueRouteProbes.Tested(slots.ArrayOf(m.Value), "b"))));
    }

    [Fact]
    public void ADependentParameterIsComparedWithItsValueAndARefinementByItsPredicate()
    {
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var value = HandBuiltRefinements.Local(UnknownType.Instance, "x");
        var small = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 5L, 10L, "Small"), null);
        var whole = new RefinementArgument(slots.Int, slots.Int, null);

        Assert.Equal("(x is int[] b && b.Length == ((int)TN.Value))", Emit(ValueRouteProbes.Is(slots, value, ValueRouteProbes.Tested(slots.ArrayOf(slots.Dependent("N")), "b"))));
        Assert.Equal("(x is int[] b && b.Length >= 5 && b.Length <= 10)", Emit(ValueRouteProbes.Is(slots, value, ValueRouteProbes.Tested(slots.ArrayOf(small), "b"))));
        Assert.Equal("x is int[] b", Emit(ValueRouteProbes.Is(slots, value, ValueRouteProbes.Tested(slots.ArrayOf(whole), "b"))));
    }

    [Fact]
    public void ACaptureWithNoKeptRefinementIsRefusedRatherThanGuessed()
    {
        var m = slots.Capture(new LocalVariable("m", slots.Int));
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitExpression(
            ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "x"), ValueRouteProbes.Tested(slots.ArrayOf(m.Value), "b")),
            new CSharpWriter(), diagnostics);

        Assert.True(diagnostics.HasErrors);
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join(" | ", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return writer.ToString();
    }
}