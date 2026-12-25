using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class NestedRefinementStorageDefaultTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public void AZeroedRefinementIsCheckedThroughEveryGenericStorageLayer(int depth, bool admitsZero)
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        IMistType value = refine.Refine(shapes.Integer, admitsZero ? ComparisonKind.GreaterThanOrEqual : ComparisonKind.GreaterThan, 0L);
        for(var i = 0; i < depth; i++)
        {
            value = Construct(shapes.Box(isStruct: true, name: $"Layer{i}"), value);
        }

        var owner = shapes.Type("Owner", isStruct: true);
        _ = Slot(owner, "Held", value);
        var slot = Assert.Single(InstanceStorage.Of(owner));

        Assert.Equal(!admitsZero, StorageDefaults.ZeroRefused(owner, slot));
        Assert.Equal(admitsZero, StorageDefaults.HasConstructorDefault(slot));
    }

    [Fact]
    public void AnInitializerReplacesTheRefinementsZero()
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        var positive = refine.Refine(shapes.Integer, ComparisonKind.GreaterThan, 0L);
        var inner = shapes.Type("Inner", isStruct: true);
        _ = Slot(inner, "Positive", positive, HandBuiltModel.Literal(shapes.Integer, 1L));
        var outer = shapes.Type("Outer", isStruct: true);
        _ = Slot(outer, "Held", inner);

        Assert.False(StorageDefaults.ZeroRefused(outer, Assert.Single(InstanceStorage.Of(outer))));
    }
}