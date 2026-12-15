using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class ClosingAsDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConcreteClosingUsesATypeTestWhenItsSlotMayMatch(bool isStruct)
    {
        MemberType definition = isStruct ? new StructType("Cell", "Probe", new Scope(null), null, null) : HandBuiltModel.Class("Ring");
        _ = HandBuiltSlots.Generic(definition, "N", slots.Int);
        var held = slots.Closed(definition, Range(1, 5, "Low"));
        var literal = slots.Closed(definition, slots.Literal(5));
        var overlapping = slots.Closed(definition, Range(4, 8, "Overlapping"));

        Assert.Equal(AsConversionKind.Narrowing, OperatorBinder.Classify(held, literal).Kind);
        Assert.Equal(AsConversionKind.Narrowing, OperatorBinder.Classify(held, overlapping).Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConcreteClosingWithDisjointSlotsKeepsMist0403(bool isStruct)
    {
        MemberType definition = isStruct ? new StructType("Cell", "Probe", new Scope(null), null, null) : HandBuiltModel.Class("Ring");
        _ = HandBuiltSlots.Generic(definition, "N", slots.Int);
        var held = slots.Closed(definition, Range(1, 5, "Low"));
        var literal = slots.Closed(definition, slots.Literal(15));
        var disjoint = slots.Closed(definition, Range(6, 10, "Disjoint"));

        Assert.Equal("MIST0403", OperatorBinder.AsFinding(held, literal)?.Number.Value);
        Assert.Equal("MIST0403", OperatorBinder.AsFinding(held, disjoint)?.Number.Value);
    }

    [Fact]
    public void AnAbstractClosingCanTestForAnotherClosingOfTheSameObject()
    {
        var definition = HandBuiltSlots.Generic(new AbstractType("ISized", "Probe", new Scope(null), null, null), "N", slots.Int);
        var held = slots.Closed(definition, Range(2, 10, "AboveOne"));
        var tested = slots.Closed(definition, slots.Literal(1));

        Assert.Equal(AsConversionKind.Narrowing, OperatorBinder.Classify(held, tested).Kind);
    }

    [Fact]
    public void AnOverlappingSlotCannotMakeAnOrdinaryTypeArgumentMatch()
    {
        var definition = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring"), "N", slots.Int);
        definition.TypeParametersList.Add(new TypeParameter("T", 1, definition.Scope, definition));
        var held = slots.Closed(definition, Range(1, 5, "Low"), slots.Int);
        var tested = slots.Closed(definition, slots.Literal(5), slots.Refinements.String);

        Assert.Equal("MIST0403", OperatorBinder.AsFinding(held, tested)?.Number.Value);
    }

    private RefinementArgument Range(long low, long high, string name)
    {
        return new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, low, high, name), null);
    }
}