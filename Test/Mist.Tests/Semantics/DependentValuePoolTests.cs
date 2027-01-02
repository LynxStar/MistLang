using System.Reflection;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class DependentValuePoolTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblySuppliesThePoolDecisions()
    {
        var expected = typeof(DependentValuePoolTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var helper = typeof(DependentValues);

        Assert.Equal(expected, helper.Assembly.GetName().Name);
        Assert.Same(helper, typeof(TypeInterner).Assembly.GetType(helper.FullName!) ?? helper);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(1L, 1L, true, true)]
    [InlineData(1L, 1L, false, false)]
    [InlineData(1L, true, true, false)]
    [InlineData(65L, 'A', true, false)]
    [InlineData(-1L, ulong.MaxValue, true, false)]
    public void KeysCompareDomainReferencesAndBoxedValues(object left, object right, bool sameDomain, bool equal)
    {
        var domain = HandBuiltModel.Class("D");
        var other = sameDomain ? domain : HandBuiltModel.Class("D");

        Assert.Equal(equal, DependentValues.Same(domain, left, other, right));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void CollidingLiftsRemainIndividuallyAddressableAndListedOnceInInsertionOrder()
    {
        var pool = new TypeInterner();
        var domain = HandBuiltModel.Class("D");
        Assert.Equal(DependentValues.Hash(domain, 0L), DependentValues.Hash(domain, -1L));

        var first = pool.LiftLiteral(domain, 0L);
        var second = pool.LiftLiteral(domain, -1L);

        Assert.NotSame(first, second);
        Assert.Same(first, pool.LiftLiteral(domain, 0UL));
        Assert.Same(second, pool.LiftLiteral(domain, -1L));
        Assert.Equal([first, second], pool.LiftedTypes);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(null, 1L, false)]
    [InlineData("String", 1L, false)]
    [InlineData("Byte", 256L, false)]
    [InlineData("Byte", 255L, true)]
    public void OnlyAnAdmissibleReadPublishesARelift(string? name, long value, bool allowed)
    {
        var pool = new TypeInterner();
        var domain = name is null ? null : new StructType(name, "Standard", new Scope(null), null, null);
        var slot = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = domain };
        var closing = pool.LiftLiteral(HandBuiltModel.Class("Int32"), value);

        var read = pool.ReadOf(slot, closing);

        if(allowed)
        {
            Assert.Same(domain, Assert.IsType<LiftedType>(read).Type);
            Assert.Same(read, pool.Relift(closing, domain!));
            Assert.Equal(2, pool.LiftedTypes.Count);
        }
        else
        {
            Assert.Same(closing, read);
            Assert.Same(closing, Assert.Single(pool.LiftedTypes));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ForksShareAllThreePoolsAndIsolatedInternersShareNone()
    {
        var root = new TypeInterner();
        var fork = root.Fork([]);
        var isolated = root.Isolated();
        var domain = HandBuiltModel.Class("D");
        var range = HandBuiltModel.Refined(domain, "R");
        var slot = new TypeParameter("N", 0, new Scope(null), null);
        var other = new TypeParameter("N", 0, new Scope(null), null);

        var lift = fork.LiftLiteral(domain, ulong.MaxValue);
        var unknown = fork.GetOrCreateUnknownValue(domain);
        var refinement = fork.GetOrCreateRefinement(domain, range, null, slot);

        Assert.Same(lift, root.Relift(lift, domain));
        Assert.Same(unknown, root.GetOrCreateUnknownValue(domain));
        Assert.Same(refinement, root.GetOrCreateRefinement(domain, range, null, slot));
        Assert.NotSame(refinement, root.GetOrCreateRefinement(domain, range, null, other));
        Assert.Same(lift, Assert.Single(root.LiftedTypes));

        Assert.Empty(isolated.LiftedTypes);
        var copy = isolated.Relift(lift, domain);
        Assert.NotSame(lift, copy);
        Assert.Same(lift.Value, copy.Value);
        Assert.NotSame(unknown, isolated.GetOrCreateUnknownValue(domain));
        Assert.NotSame(refinement, isolated.GetOrCreateRefinement(domain, range, null, slot));
    }
}