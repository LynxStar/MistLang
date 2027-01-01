using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class TupleLiteralArgumentSettlementTests
{
    [Theory]
    [InlineData(false, "direct")]
    [InlineData(true, "direct")]
    [InlineData(false, "arm")]
    [InlineData(true, "arm")]
    [InlineData(false, "element")]
    public void ArgumentSettlementTypesTheLiteralWithTheSelectedClosing(bool inUnion, string location)
    {
        var binding = new BindingFragments();
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var n = new LocalVariable("n", slots.Int);
        var interner = binding.Built.Interner;
        var parameter = slots.Dependent("N");
        var open = interner.GetOrCreateConstructedType(ring, [parameter]);
        var inferred = slots.Capture(n).Value;
        var inferredRing = interner.GetOrCreateConstructedType(ring, [inferred]);
        var closed = interner.GetOrCreateTupleType([inferredRing, slots.Int]);
        var declared = interner.GetOrCreateTupleType([open, slots.Int]);
        var target = inUnion ? interner.GetOrCreateUnionType([declared, slots.Refinements.String]) : declared;
        var capture = slots.Capture(n, slots.Int);
        var actual = interner.GetOrCreateConstructedType(ring, [capture.Value]);
        var value = new NewExpression(HandBuiltModel.Node(), actual, [], null, [], []) { Captures = [capture] };
        var scrutinee = HandBuiltRefinements.Read(n);
        var pattern = new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null);
        Expression element = location == "element" ? PatternFragments.Switch(scrutinee, open, PatternFragments.Arm(pattern, value)) : value;
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [element, slots.Refinements.Literal(1L)], [null, null], declared);

        Expression argument = location == "arm" ? PatternFragments.Switch(scrutinee, target, PatternFragments.Arm(pattern, literal)) : literal;

        var substitution = TypeSubstitution.ForParameters([parameter], [inferred]);
        var form = CallForm.Close([new Parameter("value", target)], substitution, [argument], interner);
        var arguments = ArgumentBinder.Settle([argument], form, substitution, binding.Binding, binding.Builder);
        var result = Assert.Single(arguments);
        if(location == "arm")
        {
            var switched = Assert.IsType<SwitchExpression>(result);
            Assert.Same(inUnion ? interner.GetOrCreateUnionType([closed, slots.Refinements.String]) : closed, switched.Type);
            result = Assert.Single(switched.Arms).Result;
        }

        var settled = Assert.IsType<TupleLiteralExpression>(result);
        Assert.Same(closed, settled.Type);
        var first = settled.Elements[0];
        if(location == "element")
        {
            var switched = Assert.IsType<SwitchExpression>(first);
            Assert.Same(inferredRing, switched.Type);
            first = Assert.Single(switched.Arms).Result;
        }

        Assert.Same(value, first);
    }
}