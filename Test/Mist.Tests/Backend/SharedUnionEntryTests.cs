using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SharedUnionEntryTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly ConstructedType five;
    private readonly ConstructedType seven;
    private readonly UnionType union;

    public SharedUnionEntryTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        five = slots.Closed(ring, slots.Literal(5));
        seven = slots.Closed(ring, slots.Literal(7));
        union = new UnionType([five, seven]);
    }

    [Fact]
    public void OneConversionEntersTheCarrierAndWideningReadsOneEntry()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var wider = new UnionType([five, seven, slots.Refinements.String]);
        var name = UnionCarrierNames.CarrierName(union);
        var target = UnionCarrierNames.CarrierName(wider);
        var carriers = new Dictionary<string, UnionType> { [name] = union, [target] = wider };

        var shared = Carrier(name, union, carriers);
        Assert.Contains($"implicit operator {name}(Probe.Ring value)", shared, StringComparison.Ordinal);
        Assert.Equal(2, shared.Split("implicit operator", StringSplitOptions.None).Length);
        var widened = Carrier(target, wider, carriers);
        Assert.Contains($"implicit operator {target}({name} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"=> new {target}(1, value.AsRing_1_Int32);", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void IsAndItsBindingReadTheEntryAndCompareTheTestedSlot()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(), SevenPattern(), slots.Refinements.Bool);

        Assert.Equal("u.AsRing_1_Int32OrNull is Probe.Ring { __N: 7 } r", Emit(test));
    }

    [Fact]
    public void IsNotNegatesTheEntryAndSlotTestTogether()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var inner = new TypeTestPattern(HandBuiltModel.Node(), seven, null, seven);
        var negated = new NegatedPattern(HandBuiltModel.Node(), union, inner);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(), negated, slots.Refinements.Bool);

        var emitted = Emit(test);
        Assert.Contains("&& !(", emitted, StringComparison.Ordinal);
        Assert.Contains(".AsRing_1_Int32OrNull is Probe.Ring { __N: 7 }", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AsChecksTheSlotBeforeReturningAnOptional()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var conversion = new AsExpression(HandBuiltModel.Node(7), Read(), seven, AsConversionKind.Narrowing, seven,
            new UnionType([seven, slots.Refinements.Built.Type("Void")]));

        Assert.Equal("(u.AsRing_1_Int32OrNull is Probe.Ring { __N: 7 } __as7 ? __as7 : default(Probe.Ring?))", Emit(conversion));
    }

    [Fact]
    public void AGuardedArmReadsTheSharedEntryBeforeTestingTheSlot()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var predicates = SlotPredicates.Enter(new SlotRefinements());
        var nearSeven = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 6L, 8L, "NearSeven"), null);
        var tested = slots.Closed(ring, nearSeven);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), tested, new LocalVariable("r", tested), seven);
        var switched = new SwitchExpression(HandBuiltModel.Node(), Read(),
        [
            new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(slots.Int, 7L)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), union, null), null, HandBuiltModel.Literal(slots.Int, 0L)),
        ], slots.Int);

        Assert.Equal("u switch { { AsRing_1_Int32OrNull: Probe.Ring r } when r.__N >= 6 && r.__N <= 8 => 7, var _ => 0 }", Emit(switched));
    }

    [Fact]
    public void AUnionNestedInATupleKeepsItsCarrier()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var carrier = UnionCarrierNames.CarrierName(union);
        Assert.Equal($"({carrier}, int)", TypeNameEmitter.Emit(new TupleType([union, slots.Int])));
    }

    [Fact]
    public void WideningCanDeclareAnOperatorForEachNamespaceSpecificCarrier()
    {
        var first = new ClassType("Foo", "A_B", new Scope(null), null, null);
        var second = new ClassType("Foo", "A.B", new Scope(null), null, null);
        var text = slots.Refinements.String;
        var left = new UnionType([first, text]);
        var right = new UnionType([second, text]);
        var wide = new UnionType([first, second, text]);
        using var scope = UnionCarrierNames.Disambiguating([left, right, wide]);
        var leftName = UnionCarrierNames.CarrierName(left);
        var rightName = UnionCarrierNames.CarrierName(right);
        var wideName = UnionCarrierNames.CarrierName(wide);
        var carriers = new Dictionary<string, UnionType> { [leftName] = left, [rightName] = right, [wideName] = wide };

        Assert.NotEqual(leftName, rightName);
        var widened = Carrier(wideName, wide, carriers);
        Assert.Contains($"implicit operator {wideName}({leftName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"implicit operator {wideName}({rightName} value)", widened, StringComparison.Ordinal);
    }

    [Fact]
    public void WideningFindsTheEntryWhenTheSourceCarrierRepresentsAnotherClosing()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var text = slots.Refinements.String;
        var nine = slots.Closed(ring, slots.Literal(9));
        var representative = new UnionType([nine, text]);
        var source = new UnionType([five, text]);
        var target = new UnionType([five, seven, text]);
        var sourceName = UnionCarrierNames.CarrierName(source);
        var targetName = UnionCarrierNames.CarrierName(target);
        var carriers = new Dictionary<string, UnionType> { [sourceName] = representative, [targetName] = target };

        Assert.Equal(sourceName, UnionCarrierNames.CarrierName(representative));
        var widened = Carrier(targetName, target, carriers);
        Assert.Contains($"implicit operator {targetName}({sourceName} value)", widened, StringComparison.Ordinal);
        Assert.Contains($"value.IsRing_1_Int32 ? new {targetName}(1, value.AsRing_1_Int32)", widened, StringComparison.Ordinal);
    }

    private LocalReferenceExpression Read()
    {
        return HandBuiltRefinements.Local(union, "u");
    }

    private TypeTestPattern SevenPattern()
    {
        return new TypeTestPattern(HandBuiltModel.Node(), seven, new LocalVariable("r", seven), seven);
    }

    private static string Carrier(string name, UnionType carried, Dictionary<string, UnionType> carriers)
    {
        var writer = new CSharpWriter();
        UnionCarrierEmitter.Emit(name, carried, carriers, writer);
        return writer.ToString();
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var result = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return result;
    }
}