using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class InternerKeyPoolTests
{
    private static readonly ClassType First = new("First", "Probe", new Scope(null), null, null);
    private static readonly ClassType Second = new("Second", "Probe", new Scope(null), null, null);

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(2)]
    public void ArrayRankHasItsOwnCanonicalConstruction(int? rank)
    {
        var interner = new TypeInterner();
        var original = interner.GetOrCreateConstructedType(First, [Second], clrNonVectorArrayRank: rank);
        var other = interner.GetOrCreateConstructedType(First, [Second], clrNonVectorArrayRank: 3);

        Assert.Same(original, interner.GetOrCreateConstructedType(First, [Second], clrNonVectorArrayRank: rank));
        Assert.NotSame(original, other);
    }

    [Theory]
    [InlineData("purity")]
    [InlineData("delegate")]
    [InlineData("order")]
    public void FunctionOuterKeyRetainsItsDistinctionsAndItsSeparatePool(string variant)
    {
        var interner = new TypeInterner();
        var original = interner.GetOrCreateFunctionType([First, Second], First);
        var other = interner.GetOrCreateFunctionType(
            variant == "order" ? [Second, First] : [First, Second], First,
            isPure: variant == "purity", clrDelegateType: variant == "delegate" ? Second : null);

        Assert.Same(original, interner.GetOrCreateFunctionType([First, Second], First));
        Assert.NotSame(original, other);
        Assert.NotSame(original, interner.GetOrCreateTupleType([First, Second, First]));
    }

    [Fact]
    public void UnionPermutationsDuplicatesAndNestingReachTheSamePoolEntry()
    {
        var interner = new TypeInterner();
        var original = interner.GetOrCreateUnionType([First, Second]);

        Assert.Same(original, interner.GetOrCreateUnionType([Second, First]));
        Assert.Same(original, interner.GetOrCreateUnionType([Second, original, First]));
        Assert.Same(original, Assert.Single(interner.UnionTypes));
    }

    [Theory]
    [InlineData("name")]
    [InlineData("type")]
    public void AnonymousKeysSeparateCollidingDictionaryCandidatesAndPoolEntries(string variant)
    {
        var original = new InternerAnonymousKey(["X"], [First]);
        var other = new InternerAnonymousKey([variant == "name" ? "x" : "X"], [variant == "type" ? Second : First]);
        var dictionary = new Dictionary<InternerAnonymousKey, object>(new CollisionComparer());
        var first = new object();
        var second = new object();
        dictionary.Add(original, first);
        dictionary.Add(other, second);

        Assert.Same(first, dictionary[new InternerAnonymousKey(["X"], [First])]);
        Assert.Same(second, dictionary[other]);
        var interner = new TypeInterner();
        var interned = interner.GetOrCreateAnonymousType(["X"], [First]);
        Assert.Same(interned, interner.GetOrCreateAnonymousType(["X"], [First]));
        Assert.NotSame(interned, interner.GetOrCreateAnonymousType(
            [variant == "name" ? "x" : "X"], [variant == "type" ? Second : First]));
    }

    private sealed class CollisionComparer : IEqualityComparer<InternerAnonymousKey>
    {
        public bool Equals(InternerAnonymousKey x, InternerAnonymousKey y)
        {
            return x.Equals(y);
        }

        public int GetHashCode(InternerAnonymousKey obj)
        {
            return 0;
        }
    }
}