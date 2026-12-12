using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleConstituentEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ATuplePatternTestsTheStoredSlotBeforeReencodingTheStructBinding(bool literal, bool named)
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var cell = ValueRouteProbes.Cell(slots, out var parameter);
        var local = new LocalVariable("n", slots.Int);
        var stored = slots.Capture(local, slots.Int);
        var captured = slots.Capture(local, slots.Int);
        var storage = interner.GetOrCreateTupleType([slots.Closed(cell, stored.Value), slots.Int]);
        IMistType argument = literal ? slots.Literal(5) : captured.Value;
        var target = interner.GetOrCreateTupleType([slots.Closed(cell, argument), slots.Int]);
        var constituent = named ? interner.GetOrCreateTupleType([new NamedTupleType(storage, ["cell", "count"]), slots.Refinements.String]) : storage;
        var tested = named ? interner.GetOrCreateTupleType([new NamedTupleType(target, ["cell", "count"]), slots.Refinements.String]) : target;
        var union = interner.GetOrCreateUnionType([constituent, slots.Refinements.String]);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("p", tested), constituent)
        {
            Captures = literal ? [] : [captured],
            TupleSlotConstituents = [constituent],
        };

        using var routes = SlotRoutes.Enter([parameter]);
        using var kept = ValueRouteProbes.Kept((stored, 5, 5), (captured, 5, 5));
        var expression = ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(union, "b"), pattern);
        var emitted = ValueRouteProbes.Emit(expression);

        Assert.Contains(" is { } ", emitted, StringComparison.Ordinal);
        var check = literal ? ".Item1 is { __N: 5 }" : ".Item1.__N == 5";
        const string reencode = ".Item1.\u01C0As<Const_5>()";
        Assert.Contains(check, emitted, StringComparison.Ordinal);
        Assert.Contains(reencode, emitted, StringComparison.Ordinal);
        Assert.True(emitted.IndexOf(check, StringComparison.Ordinal) < emitted.IndexOf(reencode, StringComparison.Ordinal));

        if(named)
        {
            Assert.Contains($"({TypeNameEmitter.Emit(tested)})", emitted, StringComparison.Ordinal);
        }

        Assert.Contains(" is var p)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownClosingDoesNotSpellDynamicInATupleDeclarationPattern(bool unknownStorage)
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var ring = ValueRouteProbes.Ring(slots, out _);
        var known = interner.GetOrCreateTupleType([slots.Closed(ring, slots.Literal(5)), slots.Int]);
        var unknown = interner.GetOrCreateTupleType([slots.Closed(ring, new UnknownValueType(slots.Int)), slots.Int]);
        var (constituent, tested) = unknownStorage ? (unknown, known) : (known, unknown);
        var union = interner.GetOrCreateUnionType([constituent, slots.Refinements.String]);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("p", tested), constituent) { TupleSlotConstituents = [constituent] };
        var expression = ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(union, "b"), pattern);
        var emitted = ValueRouteProbes.Emit(expression);

        Assert.Contains(" is { } ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(" is dynamic", emitted, StringComparison.Ordinal);
        Assert.Contains($"({TypeNameEmitter.Emit(tested)})", emitted, StringComparison.Ordinal);
        if(unknownStorage)
        {
            Assert.Contains($"is {TypeNameEmitter.Emit(known.ElementTypes[0])} ", emitted, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATuplePropertyClauseRetainsTheTestedBinding(bool withMember)
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var ring = ValueRouteProbes.Ring(slots, out _);
        var tested = interner.GetOrCreateTupleType([slots.Closed(ring, slots.Literal(5)), slots.Int]);
        var union = interner.GetOrCreateUnionType([tested, slots.Refinements.String]);
        var node = HandBuiltModel.Node();
        var typeTest = new TypeTestPattern(node, tested, binding: null, tested) { TupleSlotConstituents = [tested] };
        var count = new ComparisonPattern(node, slots.Int, ComparisonKind.Equal, slots.Refinements.Literal(1L));
        IReadOnlyList<PropertySubpattern> subpatterns = withMember
            ? [new PropertySubpattern(node, "Item2", count, slots.Int, new NotFoundResult())]
            : [];
        var property = new PropertyPattern(node, tested, subpatterns, new LocalVariable("p", tested), typeTest);
        var expression = ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(union, "b"), property);
        var emitted = ValueRouteProbes.Emit(expression);

        Assert.DoesNotContain(withMember ? "{ } { Item2:" : "{ } { }", emitted, StringComparison.Ordinal);
        Assert.Contains(withMember ? " is { Item2: 1 } p)" : " is { } p", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompatibleTupleAccessorsSupplyOneTestedBinding(bool switchArm)
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var ring = ValueRouteProbes.Ring(slots, out _);
        var exact = interner.GetOrCreateTupleType([slots.Closed(ring, slots.Literal(5)), slots.Int]);
        var wide = interner.GetOrCreateTupleType([slots.Closed(ring, new UnknownValueType(slots.Int)), slots.Int]);
        var union = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([exact, wide, slots.Refinements.String]));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), exact, new LocalVariable("p", exact), exact)
        {
            TupleSlotConstituents = [exact, wide],
        };
        var scrutinee = HandBuiltRefinements.Local(union, "b");
        Expression expression = switchArm
            ? ValueRouteProbes.Switch(slots, scrutinee, pattern)
            : ValueRouteProbes.Is(slots, scrutinee, pattern);
        var emitted = ValueRouteProbes.Emit(expression);

        Assert.Contains($"{{ {UnionCarrierNames.NarrowingAccessor(exact, union)}: {{ }} ", emitted, StringComparison.Ordinal);
        Assert.Contains($"{{ {UnionCarrierNames.NarrowingAccessor(wide, union)}: {{ }} ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(UnionCarrierNames.NarrowingAccessor(slots.Refinements.String, union), emitted, StringComparison.Ordinal);
        Assert.Contains(" is { } p)", emitted, StringComparison.Ordinal);
    }
}