using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class ClosingStorageDecisionTests
{
    [Fact]
    public void NeitherTheDependentParameterNorItsReadThroughAnInstanceIsAssignable()
    {
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var capacity = Assert.Single(ring.TypeParametersList);
        var instance = HandBuiltRefinements.Local(slots.Closed(ring, slots.Literal(15)), "ring");

        var parameter = new TypeReferenceExpression(HandBuiltModel.Node(), capacity);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), instance, capacity.Name, slots.Int, member: new TypeResult(capacity));

        Assert.Equal("dependent parameter 'Capacity'", StorageLocations.NotAssignable(parameter));
        Assert.Equal("a computed value", StorageLocations.NotAssignable(read));
    }
}