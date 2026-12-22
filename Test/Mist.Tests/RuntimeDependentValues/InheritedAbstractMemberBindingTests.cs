using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.RuntimeDependentValues;

public sealed class InheritedAbstractMemberBindingTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void AnUnknownForwardedToAnotherSlotTakesTheDestinationDomain()
    {
        var slots = new HandBuiltSlots();
        var declaring = Abstract("IBase<>", "N", slots);
        var slot = declaring.TypeParametersList[0];
        var substitution = TypeSubstitution.ForReceiver(slots.Closed(declaring, UnknownType.Instance));
        var interner = slots.Refinements.Built.Interner;
        var target = Assert.IsType<ConstructedType>(substitution.Apply(slots.ArrayOf(slot), interner));
        var accepted = slots.ArrayOf(slots.Literal(20));
        var otherDomain = slots.ArrayOf(new LiftedType(slots.Refinements.Built.Type("Int64"), 20L));

        Assert.Same(UnknownType.Instance, target.TypeArguments[1]);
        Assert.Same(slots.ZeroOrPositive, Assert.IsType<UnknownValueType>(substitution.Apply(slot, interner)).Domain);
        Assert.True(ConversionClassifier.AgreesUpToUnknownValues(accepted, target));
        Assert.False(ConversionClassifier.AgreesUpToUnknownValues(otherDomain, target));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInheritedSlotReadUsesTheReceiversOwnParameterOnlyWhenTheBaseForwardsIt()
    {
        var slots = new HandBuiltSlots();
        var interner = slots.Refinements.Built.Interner;
        var root = Abstract("IBase<>", "K", slots);
        var derived = Abstract("ILeaf<>", "N", slots);
        var own = derived.TypeParametersList[0];
        var receiver = slots.Closed(derived, UnknownType.Instance);
        var forwarded = new TypeResult(root.TypeParametersList[0], [slots.Closed(root, own)]);
        var fixedClosing = new TypeResult(root.TypeParametersList[0], [slots.Closed(root, slots.Literal(19))]);

        Assert.Same(own, InstanceSlotRead.ThroughReceiver(forwarded, receiver, interner).Type);
        Assert.Same(fixedClosing, InstanceSlotRead.ThroughReceiver(fixedClosing, receiver, interner));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallRecordsTheInheritedConstructionsOfItsSelectedMethod(bool generic)
    {
        var f = new BindingFragments();
        var slots = new HandBuiltSlots();
        var root = Abstract("IBase<>", "K", slots);
        var middle = Abstract("IMore<>", "M", slots);
        var derived = Abstract("ILeaf<>", "N", slots);
        var inherited = slots.Closed(root, middle.TypeParametersList[0]);
        var nearer = slots.Closed(middle, derived.TypeParametersList[0]);
        middle.BaseAbstractTypes.Add(inherited);
        derived.BaseAbstractTypes.Add(nearer);
        var method = Member(root, "Make", slots.ArrayOf(root.TypeParametersList[0]));
        var suffix = At<MethodCallSuffixPostfixSuffixNode>();
        suffix.Name = Token("Make");
        if(generic)
        {
            _ = Parameter(method, "T");
            suffix.TypeArgs = TypeArguments("String");
        }

        _ = f.Local("m", slots.Closed(derived, UnknownType.Instance));

        var bound = Assert.IsType<InvocationExpression>(f.Bind(Identifier("m"), suffix));

        Assert.Same(method, bound.Method);
        var access = Assert.IsType<MemberAccessExpression>(bound.Receiver);
        var group = Assert.IsType<MethodGroupResult>(access.Member);
        Assert.Equal([nearer, inherited], group.Paths![method]);
        var result = Assert.IsType<ConstructedType>(bound.Type);
        Assert.Same(UnknownType.Instance, result.TypeArguments[1]);
    }

    private static AbstractType Abstract(string name, string slot, HandBuiltSlots slots)
    {
        return (AbstractType)HandBuiltSlots.Generic(new AbstractType(name, "Probe", new Scope(null), null, null), slot, slots.ZeroOrPositive);
    }
}