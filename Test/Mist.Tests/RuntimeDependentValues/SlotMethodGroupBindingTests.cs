using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    [Fact]
    public void AGroupCanReadAnUnknownSlotCarriedByAnEnclosingType()
    {
        var binding = new BindingFragments();
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var inner = new ClassType("Inner", ring.NamespaceName, ring.Scope, ring, null);
        var m = slots.Dependent("M");
        var unknown = new UnknownValueType(slots.Int);
        var open = new ConstructedType(inner, [], slots.Closed(ring, m));
        var held = new ConstructedType(inner, [], slots.Closed(ring, unknown));
        var get = new Method("Get", slots.Int, [new Parameter("ring", open)], default);
        get.TypeParametersList.Add(m);
        m.DeclaringMethod = get;
        var group = new MethodGroupExpression(HandBuiltModel.Node(), null, get.Name, [get], null)
        {
            StatedTypeArguments = [unknown],
        };
        var target = new FunctionType([held], slots.Int);

        var converted = MethodGroupConversion.Convert(group, target, binding.Builder, out _);

        var reference = Assert.IsType<FunctionReferenceExpression>(converted);
        Assert.Same(get, reference.Method);
        Assert.Empty(binding.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "value", false)]
    [InlineData(true, "value", true)]
    [InlineData(false, "type", true)]
    [InlineData(false, "none", true)]
    public void AMethodOfAnExtensionReadsItsBlocksUnknownSlotOnlyFromAReceiverValue(bool isStatic, string written, bool refused)
    {
        var binding = new BindingFragments();
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var held = slots.Closed(ring, new UnknownValueType(slots.Int));
        var n = slots.Dependent("N");
        var block = new ExtensionBlock("self", "", new Scope(null), null) { ResolvedReceiverType = slots.Closed(ring, n) };
        block.TypeParametersList.Add(n);
        var count = new Method("Count", slots.Int, [], new MemberModifiers { IsStatic = isStatic })
        {
            ClosedBlock = block,
            BlockClosing = TypeSubstitution.ForParameters([n], [UnknownType.Instance]),
        };
        Expression? receiver = written switch
        {
            "value" => HandBuiltRefinements.Local(held, "r"),
            "type" => new TypeReferenceExpression(HandBuiltModel.Node(), held),
            _ => null,
        };

        var failed = SlotInference.RefuseUncarried(
            new SlotUse(count, TypeSubstitution.Empty, receiver, slots.Refinements.Built.Interner), readsArguments: true, HandBuiltModel.Node(), binding.Builder);

        Assert.Equal(refused, failed);
        Assert.Equal(refused ? ["MIST0490"] : [], binding.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }
}