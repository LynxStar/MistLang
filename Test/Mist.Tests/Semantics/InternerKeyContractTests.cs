using System.Reflection;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class InternerKeyContractTests
{
    private static readonly ClassType Definition = Type("Box");
    private static readonly ClassType First = Type("Item");
    private static readonly ClassType Second = Type("Item");

    [Theory]
    [InlineData("same", true)]
    [InlineData("definition", false)]
    [InlineData("enclosing", false)]
    [InlineData("absent-enclosing", false)]
    [InlineData("rank", false)]
    [InlineData("absent-rank", false)]
    [InlineData("order", false)]
    [InlineData("count", false)]
    public void ConstructedKeysCompareEveryComponent(string variant, bool equal)
    {
        var original = new InternerConstructedKey(Definition, [First, Second], First, 2);
        var other = new InternerConstructedKey(
            variant == "definition" ? Type("Box") : Definition,
            variant == "order" ? [Second, First] : variant == "count" ? [First] : [First, Second],
            variant == "absent-enclosing" ? null : variant == "enclosing" ? Second : First,
            variant == "absent-rank" ? null : variant == "rank" ? 3 : 2);

        Assert.Equal(equal, original.Equals(other));
        Assert.Equal(equal, original.Equals((object)other));
        Assert.False(original.Equals(new object()));
        Assert.False(original.Equals(null));
        if(equal)
        {
            Assert.Equal(original.GetHashCode(), other.GetHashCode());
        }
    }

    [Theory]
    [InlineData("same", true)]
    [InlineData("order", false)]
    [InlineData("count", false)]
    [InlineData("identity", false)]
    [InlineData("duplicate", false)]
    public void OrderedListAndNormalizedUnionKeysCompareIdentities(string variant, bool equal)
    {
        IMistType[] elements = variant switch
        {
            "order" => [Second, First],
            "count" => [First],
            "identity" => [First, Type("Item")],
            "duplicate" => [First, First],
            _ => [First, Second]
        };
        var list = new InternerTypeListKey([First, Second]);
        var otherList = new InternerTypeListKey(elements);
        var union = new InternerUnionKey([First, Second]);
        var otherUnion = new InternerUnionKey(elements);

        Assert.Equal(equal, list.Equals(otherList));
        Assert.Equal(equal, list.Equals((object)otherList));
        Assert.Equal(equal, union.Equals(otherUnion));
        Assert.Equal(equal, union.Equals((object)otherUnion));
        Assert.False(list.Equals(null));
        Assert.False(union.Equals(list));
        if(equal)
        {
            Assert.Equal(list.GetHashCode(), otherList.GetHashCode());
            Assert.Equal(union.GetHashCode(), otherUnion.GetHashCode());
        }
    }

    [Theory]
    [InlineData("same", true)]
    [InlineData("case", false)]
    [InlineData("name-order", false)]
    [InlineData("name-count", false)]
    [InlineData("type-order", false)]
    [InlineData("type-count", false)]
    [InlineData("type-identity", false)]
    public void AnonymousKeysCompareOrdinalNamesAndTypeIdentities(string variant, bool equal)
    {
        var original = new InternerAnonymousKey(["X", "Y"], [First, Second]);
        var other = new InternerAnonymousKey(
            variant == "case" ? ["x", "Y"] : variant == "name-order" ? ["Y", "X"] : variant == "name-count" ? ["X"] : ["X", "Y"],
            variant == "type-order" ? [Second, First] : variant == "type-count" ? [First] : variant == "type-identity" ? [First, Type("Item")] : [First, Second]);

        Assert.Equal(equal, original.Equals(other));
        Assert.Equal(equal, original.Equals((object)other));
        Assert.False(original.Equals(null));
        Assert.False(original.Equals(new object()));
        if(equal)
        {
            Assert.Equal(original.GetHashCode(), other.GetHashCode());
        }
    }

    [Fact]
    public void SnapshotKeysKeepTheirComparisonAndHashAfterInputMutation()
    {
        IMistType[] elements = [First];
        string[] names = ["X"];
        var constructed = new InternerConstructedKey(Definition, elements, null, null);
        var list = new InternerTypeListKey(elements);
        var anonymous = new InternerAnonymousKey(names, elements);
        var hashes = (constructed.GetHashCode(), list.GetHashCode(), anonymous.GetHashCode());

        elements[0] = Second;
        names[0] = "Y";

        Assert.Equal(new InternerConstructedKey(Definition, [First], null, null), constructed);
        Assert.Equal(new InternerTypeListKey([First]), list);
        Assert.Equal(new InternerAnonymousKey(["X"], [First]), anonymous);
        Assert.Equal(hashes, (constructed.GetHashCode(), list.GetHashCode(), anonymous.GetHashCode()));
    }

    [Fact]
    public void EmptyKeysCompareWithoutConflatingAbsentRankAndZero()
    {
        Assert.Equal(new InternerTypeListKey([]), new InternerTypeListKey([]));
        Assert.Equal(new InternerUnionKey([]), new InternerUnionKey([]));
        Assert.Equal(new InternerAnonymousKey([], []), new InternerAnonymousKey([], []));
        Assert.NotEqual(new InternerConstructedKey(Definition, [], null, null), new InternerConstructedKey(Definition, [], null, 0));
    }

    [Fact]
    public void EveryPoolUsesTheKeysAndTheRulesComeFromTheSelectedAssembly()
    {
        var expected = typeof(InternerKeyContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Type[] keys = [typeof(InternerConstructedKey), typeof(InternerTypeListKey), typeof(InternerUnionKey), typeof(InternerAnonymousKey)];
        var pools = typeof(TypeInterner).GetNestedType("Pool", BindingFlags.NonPublic)!;
        var usedKeys = pools.GetProperties(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(property => property.PropertyType.IsGenericType)
            .SelectMany(property => property.PropertyType.GetGenericArguments())
            .SelectMany(type => type.IsGenericType ? type.GetGenericArguments().Prepend(type) : [type])
            .ToArray();

        Assert.Equal(expected, typeof(InternerKeyRules).Assembly.GetName().Name);
        Assert.Same(typeof(InternerKeyRules), typeof(TypeInterner).Assembly.GetType(typeof(InternerKeyRules).FullName!) ?? typeof(InternerKeyRules));
        Assert.All(keys, key =>
        {
            Assert.Same(typeof(TypeInterner).Assembly, key.Assembly);
            Assert.Contains(key, usedKeys);
            Assert.Same(key, typeof(TypeInterner).Assembly.GetType(key.FullName!) ?? key);
        });
        Assert.DoesNotContain(typeof(TypeInterner).GetNestedTypes(BindingFlags.NonPublic), type =>
            type.Name is "ConstructedTypeKey" or "TypeListKey" or "UnionTypeKey" or "AnonymousTypeKey");
    }

    private static ClassType Type(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null);
    }
}