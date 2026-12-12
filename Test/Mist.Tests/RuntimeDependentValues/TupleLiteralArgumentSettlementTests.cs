using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class TupleLiteralArgumentSettlementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArgumentSettlementTypesTheLiteralWithTheSelectedClosing(bool inUnion)
    {
        var binding = new BindingFragments();
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var n = new LocalVariable("n", slots.Int);
        var interner = binding.Built.Interner;
        var parameter = slots.Dependent("N");
        var open = interner.GetOrCreateConstructedType(ring, [parameter]);
        var inferred = slots.Capture(n).Value;
        var closed = interner.GetOrCreateTupleType([interner.GetOrCreateConstructedType(ring, [inferred]), slots.Int]);
        var declared = interner.GetOrCreateTupleType([open, slots.Int]);
        var target = inUnion ? interner.GetOrCreateUnionType([declared, slots.Refinements.String]) : declared;
        var capture = slots.Capture(n, slots.Int);
        var actual = interner.GetOrCreateConstructedType(ring, [capture.Value]);
        var value = new NewExpression(HandBuiltModel.Node(), actual, [], null, [], []) { Captures = [capture] };
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [value, slots.Refinements.Literal(1L)], [null, null], declared);

        var arguments = ArgumentBinder.Settle([literal], [new Parameter("value", target)], TypeSubstitution.ForParameters([parameter], [inferred]), binding.Binding, binding.Builder);

        var settled = Assert.IsType<TupleLiteralExpression>(Assert.Single(arguments));
        Assert.Same(closed, settled.Type);
        Assert.Same(value, settled.Elements[0]);
    }
}