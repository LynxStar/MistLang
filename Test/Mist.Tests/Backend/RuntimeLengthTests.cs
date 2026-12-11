using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which length a test against an array or a span closing compares when the program runs
/// (runtime-dependent-values Requirement 9.2): one written with a capture, a refinement or a dependent
/// parameter, read from the CLR object's own length.
/// </summary>
[Trait("Tier", "1")]
public sealed class RuntimeLengthTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void AnArrayClosedWithACaptureARefinementOrADependentParameterComparesItsLengthSlot()
    {
        var length = slots.Array.TypeParametersList[1];
        var capture = slots.Capture(new LocalVariable("m", slots.Int)).Value;
        var small = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 5L, 10L, "Small"), null);
        var n = slots.Dependent("N");

        foreach(var argument in new IMistType[] { capture, small, n })
        {
            var compared = Assert.Single(BodyEmitter.RuntimeSlots(slots.ArrayOf(argument)));

            Assert.Same(length, compared.Slot);
            Assert.Same(argument, compared.Argument);
        }
    }

    [Fact]
    public void ASpanClosedWithACaptureComparesItsLengthSlot()
    {
        var span = ((ConstructedType)slots.Refinements.Sequence("Span")).Definition;
        var capture = slots.Capture(new LocalVariable("m", slots.Int)).Value;

        var compared = Assert.Single(BodyEmitter.RuntimeSlots(slots.Closed(span, slots.Int, capture)));

        Assert.True(LengthErasure.IsLengthSlot(compared.Slot));
    }

    [Fact]
    public void AnArrayWithALiteralOrAnUnknownLengthComparesNothingBesideItsPattern()
    {
        Assert.Empty(BodyEmitter.RuntimeSlots(slots.ArrayOf(slots.Literal(3))));
        Assert.Empty(BodyEmitter.RuntimeSlots(slots.ArrayOf(new UnknownValueType(slots.Int))));
    }

    [Fact]
    public void OnlyTheLengthOfALengthIndexedTypeIsReadAsTheObjectsLength()
    {
        var ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);

        Assert.True(LengthErasure.IsLengthSlot(slots.Array.TypeParametersList[1]));
        Assert.False(LengthErasure.IsLengthSlot(slots.Array.TypeParametersList[0]));
        Assert.False(LengthErasure.IsLengthSlot(ring.TypeParametersList[0]));
    }

    [Fact]
    public void ASequenceWhoseElementsHaveARunTimeLengthIsNamedForRefusalAsOneWithALiteralLengthIs()
    {
        var capture = slots.Capture(new LocalVariable("m", slots.Int)).Value;
        var unknown = new UnknownValueType(slots.Int);
        var nested = slots.Closed(slots.Array, slots.ArrayOf(capture), unknown);

        Assert.Same(nested, ErasedShape.UnstatedElements(nested));
        Assert.Null(ErasedShape.UnstatedElements(slots.ArrayOf(capture)));
        Assert.Null(ErasedShape.UnstatedElements(slots.Closed(slots.Array, slots.ArrayOf(unknown), unknown)));
    }
}