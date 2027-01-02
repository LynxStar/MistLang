using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class OptionalLiftingTests
{
    [Fact]
    public void LiftAndRemovalReuseCanonicalIdentityAndCollapseTheLastPresentArm()
    {
        var interner = new TypeInterner();
        var first = Type("Z");
        var second = Type("A");
        var absence = new ClassType("Void", "Standard", new Scope(null), null, null);
        var present = interner.GetOrCreateUnionType([first, second]);
        var expected = interner.GetOrCreateUnionType([absence, second, first]);

        var lifted = OptionalLifting.Lift(present, absence, interner);

        Assert.Same(expected, lifted);
        Assert.Same(lifted, OptionalLifting.Lift(lifted, absence, interner));
        Assert.Same(present, OptionalLifting.NonVoidPortion(lifted, interner));
        Assert.Same(first, OptionalLifting.NonVoidPortion(OptionalLifting.Lift(first, absence, interner), interner));
        Assert.Equal([second, first], Assert.IsType<UnionType>(present).Constituents);
    }

    [Fact]
    public void RemovingVoidNormalizesAllRemainingArmsThroughTheExistingInterner()
    {
        var interner = new TypeInterner();
        var first = Type("Z");
        var second = Type("A");
        var absence = new ClassType("Void", "Standard", new Scope(null), null, null);
        IMistType input = new UnionType([first, absence, second, first]);

        var result = OptionalLifting.NonVoidPortion(input, interner);

        Assert.Same(interner.GetOrCreateUnionType([second, first]), result);
        Assert.Equal([second, first], Assert.IsType<UnionType>(result).Constituents);
    }

    private static ClassType Type(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null);
    }
}