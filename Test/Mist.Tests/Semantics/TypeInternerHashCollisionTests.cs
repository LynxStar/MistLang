using System.Runtime.CompilerServices;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

/// <summary>
/// A dictionary compares two keys only when their hash codes agree, so a request differing by a
/// component whose identity hash differs never reaches the interner's key comparison, and the
/// distinctness tests beside this class would still pass if that comparison answered "equal". Each
/// case here differs by two instances whose identity hashes collide, which the keys' reference-identity
/// hashing cannot separate, so only the comparison keeps them apart.
/// </summary>
[Trait("Tier", "1")]
public sealed class TypeInternerHashCollisionTests
{
    private static readonly ClassType Text = new("String", "Standard", new Scope(null), null, null);

    [Fact]
    public void ConstructionsOfCollidingDefinitions_AreDistinctAndEachIsReused()
    {
        var (first, second) = CollidingPair(() => new ClassType("Box<>", "Probe", new Scope(null), null, null));
        var interner = new TypeInterner();

        var ofFirst = interner.GetOrCreateConstructedType(first, [Text]);
        var ofSecond = interner.GetOrCreateConstructedType(second, [Text]);

        Assert.NotSame(ofFirst, ofSecond);
        Assert.Same(second, ofSecond.Definition);
        Assert.Same(ofFirst, interner.GetOrCreateConstructedType(first, [Text]));
        Assert.Same(ofSecond, interner.GetOrCreateConstructedType(second, [Text]));
    }

    [Fact]
    public void ConstructionsOverCollidingArguments_AreDistinctAndEachIsReused()
    {
        var (first, second) = CollidingPair(() => new ClassType("Item", "Probe", new Scope(null), null, null));
        var definition = new ClassType("Pair<>", "Probe", new Scope(null), null, null);
        var interner = new TypeInterner();

        var ofFirst = interner.GetOrCreateConstructedType(definition, [Text, first]);
        var ofSecond = interner.GetOrCreateConstructedType(definition, [Text, second]);

        Assert.NotSame(ofFirst, ofSecond);
        Assert.Same(second, ofSecond.TypeArguments[1]);
        Assert.Same(ofFirst, interner.GetOrCreateConstructedType(definition, [Text, first]));
        Assert.Same(ofSecond, interner.GetOrCreateConstructedType(definition, [Text, second]));
    }

    [Fact]
    public void NestedConstructionsUnderCollidingEnclosings_AreDistinctAndEachIsReused()
    {
        var outer = new ClassType("Outer<>", "Probe", new Scope(null), null, null);
        var inner = new ClassType("Inner<>", "Probe", new Scope(null), outer, null);
        var (first, second) = CollidingPair(() => new ConstructedType(outer, [Text]));
        var interner = new TypeInterner();

        var underFirst = interner.GetOrCreateConstructedType(inner, [Text], first);
        var underSecond = interner.GetOrCreateConstructedType(inner, [Text], second);

        Assert.NotSame(underFirst, underSecond);
        Assert.Same(second, underSecond.Enclosing);
        Assert.Same(underFirst, interner.GetOrCreateConstructedType(inner, [Text], first));
        Assert.Same(underSecond, interner.GetOrCreateConstructedType(inner, [Text], second));
    }

    [Fact]
    public void TuplesOverCollidingElements_AreDistinctAndEachIsReused()
    {
        var (first, second) = CollidingPair(() => new ClassType("Item", "Probe", new Scope(null), null, null));
        var interner = new TypeInterner();

        var ofFirst = interner.GetOrCreateTupleType([Text, first]);
        var ofSecond = interner.GetOrCreateTupleType([Text, second]);

        Assert.NotSame(ofFirst, ofSecond);
        Assert.Same(second, ofSecond.ElementTypes[1]);
        Assert.Same(ofFirst, interner.GetOrCreateTupleType([Text, first]));
        Assert.Same(ofSecond, interner.GetOrCreateTupleType([Text, second]));
    }

    [Fact]
    public void UnionsOverCollidingConstituents_AreDistinctCarriersAndEachIsReused()
    {
        var (first, second) = CollidingPair(() => new ClassType("Item", "Probe", new Scope(null), null, null));
        var interner = new TypeInterner();

        var ofFirst = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([first, Text]));
        var ofSecond = Assert.IsType<UnionType>(interner.GetOrCreateUnionType([second, Text]));

        Assert.NotSame(ofFirst, ofSecond);
        Assert.Contains(second, ofSecond.Constituents);
        Assert.DoesNotContain(first, ofSecond.Constituents);
        Assert.Same(ofFirst, interner.GetOrCreateUnionType([first, Text]));
        Assert.Same(ofSecond, interner.GetOrCreateUnionType([second, Text]));
        Assert.Equal(2, interner.UnionTypes.Count);
    }

    [Fact]
    public void AValueLiftedInCollidingDomains_IsTwoLiftedTypesAndEachIsReused()
    {
        var (first, second) = CollidingPair(() => new ClassType("Int32", "Probe", new Scope(null), null, null));
        var interner = new TypeInterner();

        var inFirst = interner.LiftLiteral(first, 5L);
        var inSecond = interner.LiftLiteral(second, 5L);

        Assert.NotSame(inFirst, inSecond);
        Assert.Same(second, inSecond.Type);
        Assert.Same(inFirst, interner.LiftLiteral(first, 5L));
        Assert.Same(inSecond, interner.LiftLiteral(second, 5L));
        Assert.Equal(2, interner.LiftedTypes.Count);
    }

    private static (T First, T Second) CollidingPair<T>(Func<T> create)
        where T : class, IMistType
    {
        var byHash = new Dictionary<int, T>();

        for(var attempt = 0; attempt < 1_000_000; attempt++)
        {
            var candidate = create();

            if(byHash.TryGetValue(RuntimeHelpers.GetHashCode(candidate), out var earlier))
            {
                return (earlier, candidate);
            }

            byHash[RuntimeHelpers.GetHashCode(candidate)] = candidate;
        }

        throw new InvalidOperationException("No two candidates shared an identity hash.");
    }
}