using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleConstituentEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATuplePatternTestsTheStoredSlotBeforeReencodingTheStructBinding(bool literal)
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var cell = ValueRouteProbes.Cell(slots, out var parameter);
        var local = new LocalVariable("n", slots.Int);
        var stored = slots.Capture(local, slots.Int);
        var captured = slots.Capture(local, slots.Int);
        var constituent = interner.GetOrCreateTupleType([slots.Closed(cell, stored.Value), slots.Int]);
        IMistType argument = literal ? slots.Literal(5) : captured.Value;
        var tested = interner.GetOrCreateTupleType([slots.Closed(cell, argument), slots.Int]);
        var union = interner.GetOrCreateUnionType([constituent, slots.Refinements.String]);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("p", tested), constituent)
        {
            Captures = literal ? [] : [captured],
            TestsTupleSlots = true,
        };

        using var routes = SlotRoutes.Enter([parameter]);
        using var kept = ValueRouteProbes.Kept((stored, 5, 5), (captured, 5, 5));
        var expression = ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(union, "b"), pattern);
        var emitted = ValueRouteProbes.Emit(expression);

        Assert.Contains($" is {TypeNameEmitter.EmitErased(constituent)} ", emitted, StringComparison.Ordinal);
        var check = literal ? ".Item1 is { __N: 5 }" : ".Item1.__N == 5";
        const string reencode = ".Item1.\u01C0As<Const_5>()";
        Assert.Contains(check, emitted, StringComparison.Ordinal);
        Assert.Contains(reencode, emitted, StringComparison.Ordinal);
        Assert.True(emitted.IndexOf(check, StringComparison.Ordinal) < emitted.IndexOf(reencode, StringComparison.Ordinal));
        Assert.Contains(" is var p)", emitted, StringComparison.Ordinal);
    }
}