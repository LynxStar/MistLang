using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class BoxedUnionPatternEmissionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AUnionNarrowingAccessorCopiesAnAnsweredStructAndSharesAnAnsweredClass(bool isStruct)
    {
        var slots = new HandBuiltSlots();
        var definition = HandBuiltSlots.Generic(
            isStruct ? HandBuiltModel.Struct("Item<>") : HandBuiltModel.Class("Item<>"), "N", slots.Int);
        var constituent = slots.Closed(definition, UnknownType.Instance);
        var union = new UnionType([constituent, slots.Refinements.String]);
        using var bases = SlotBases.Enter([definition], []);
        var emitted = UnionCarrierEmitter.NarrowingValue(union, constituent, 1);

        if(isStruct)
        {
            Assert.Contains("?.ǀCopy : (", emitted);
            Assert.EndsWith("?)null", emitted);
        }
        else
        {
            Assert.DoesNotContain("ǀCopy", emitted);
        }
    }
}