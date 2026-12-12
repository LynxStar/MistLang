using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class SlotMethodGroupBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGroupCanReadAnUnknownSlotOnlyWhenItsArgumentCarriesIt(bool nested)
    {
        var binding = new BindingFragments();
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var n = slots.Dependent("N");
        var open = slots.Closed(ring, n);
        var held = slots.Closed(ring, new UnknownValueType(slots.Int));
        var count = new Method("Count", slots.Int, [new Parameter("rings", nested ? slots.Closed(list, open) : open)], default);
        count.TypeParametersList.Add(n);
        n.DeclaringMethod = count;
        var group = new MethodGroupExpression(HandBuiltModel.Node(), null, count.Name, [count], null);
        var target = new FunctionType([nested ? slots.Closed(list, held) : held], slots.Int);

        var converted = MethodGroupConversion.Convert(group, target, binding.Builder, out _);

        if(nested)
        {
            _ = Assert.IsType<ErrorExpression>(converted);
            var refused = Assert.Single(binding.Diagnostics.ToImmutableArray());
            Assert.Equal("MIST0490", refused.Number.Value);
            Assert.StartsWith("'N' cannot be inferred from an argument of type 'List<Ring<unknown>>'", refused.Message, StringComparison.Ordinal);
        }
        else
        {
            _ = Assert.IsType<FunctionReferenceExpression>(converted);
            Assert.Empty(binding.Diagnostics.ToImmutableArray());
        }
    }
}