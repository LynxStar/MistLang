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
public sealed class NestedStructClosingTestTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownSlotOfANestedStructAdmitsEveryRefinement(bool derives)
    {
        var ring = Ring(new Scope(null), HandBuiltModel.Class("Outer"));
        ring.BaseType = derives ? HandBuiltModel.Struct("Root") : null;
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Equal("x is Probe.Outer.Ringǀ", Asked(ring, UnknownType.Instance, null));
        Assert.Matches(@"^\(x is Probe\.Outer\.Ringǀ (__e\d+) && \(\1\.ǀAs<Anchor_Integral_Min_Max>\(\) is var r\)\)$", Asked(ring, UnknownType.Instance, "r"));
        Assert.Equal("x is Probe.Outer.Ringǀ { __N: 3 }", Asked(ring, slots.Literal(3), null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheInterfaceIsDeclaredBesideANestedStructWithoutTheTypeATopLevelStructPrintsAs(bool isNested)
    {
        var ring = Ring(new Scope(null), isNested ? HandBuiltModel.Class("Outer") : null);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var anchors = SlotAnchors.Enter([]);
        var writer = new CSharpWriter();

        ValueRouteEmitter.EmitView(ring, "public ", writer);

        Assert.Contains("public interface Ringǀ", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal(!isNested, writer.ToString().Contains("internal readonly struct Ring", StringComparison.Ordinal));
    }

    private StructType Ring(Scope scope, MistType? outer)
    {
        return (StructType)HandBuiltSlots.Generic(new StructType("Ring<>", "Probe", scope, outer, null), "N", slots.Int);
    }

    private string Asked(StructType ring, IMistType argument, string? bound)
    {
        var asked = slots.Closed(ring, argument);
        var binding = bound is null ? null : new LocalVariable(bound, asked);
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"),
            new TypeTestPattern(HandBuiltModel.Node(), asked, binding), slots.Refinements.Bool));
    }
}