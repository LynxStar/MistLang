using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class DependentBoundaryDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void AnAttributeRequiresTheCapturedSlotToBeConstant()
    {
        var slot = slots.Dependent("N");
        var captured = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var found = new TypeResult(captured, null, isFailed: false, slot);
        var scope = new Scope(null);
        var attribute = new AttributeScope(scope);

        Assert.True(ScopeResolver.NonconstantAttributeSlot(found, attribute));
        Assert.False(ScopeResolver.NonconstantAttributeSlot(new TypeResult(slots.Literal(2), null, isFailed: false, slot), attribute));
        Assert.False(ScopeResolver.NonconstantAttributeSlot(found, scope));
    }

    [Fact]
    public void TheLogicalReturnLiftsBothACapturedClassAndAnUnanchoredStruct()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        var captured = slots.Closed(ring, slots.Capture(new LocalVariable("n", slots.Int)).Value);
        var forwarded = slots.Closed(cell, slots.Dependent("N"));
        var unit = slots.Refinements.Built.Type("Void");

        foreach(var result in new[] { captured, forwarded })
        {
            var lifted = RunTimeClosings.Lift(result, unit, slots.Refinements.Built.Interner);

            Assert.Same(result, OptionalUnion.InnerType(Assert.IsType<UnionType>(lifted)));
        }
    }
}