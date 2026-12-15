using Mist.Common.Collections;

namespace Mist.Tests.Common;

[Trait("Tier", "2")]
public sealed class ImmutableOrderedDictionaryRejectedInsertionTests
{
    [Fact]
    public void SnapshotsStayConsistentAfterDuplicateInsertionIsRejected()
    {
        var builder = new ImmutableOrderedDictionary<int, string>.Builder();
        builder.Add(30, "original");
        builder.Add(10, "second");

        _ = Assert.ThrowsAny<ArgumentException>(() => builder.Add(30, "duplicate"));
        AssertSnapshotMatches(builder.ToImmutable(), (30, "original"), (10, "second"));

        builder.Add(20, "third");
        AssertSnapshotMatches(builder.ToImmutable(), (30, "original"), (10, "second"), (20, "third"));
    }

    private static void AssertSnapshotMatches(
        ImmutableOrderedDictionary<int, string> snapshot,
        params (int Key, string Value)[] expectedEntries)
    {
        Assert.Equal(expectedEntries, snapshot.Select(entry => (entry.Key, entry.Value)));
        Assert.Equal(expectedEntries.Length, snapshot.Count);
        foreach(var (key, value) in expectedEntries)
        {
            Assert.Equal(value, snapshot[key]);
        }
    }
}