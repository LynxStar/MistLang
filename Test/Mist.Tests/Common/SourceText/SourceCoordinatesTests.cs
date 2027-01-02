using System.Reflection;
using Mist.Common.Source;
using TextSource = Mist.Common.Source.SourceText;

namespace Mist.Tests.Common.SourceText;

[Trait("Tier", "2")]
public sealed class SourceCoordinatesTests
{
    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, -2)]
    public void NegativeEndpointFails(int start, int length)
    {
        var source = new TextSource("test.mist", "a");
        _ = Assert.Throws<IndexOutOfRangeException>(() => source.ToLinePositionSpan(new SourceSpan(start, length)));
    }

    [Fact]
    public void ProjectionsReuseTheOriginalTextsLazyIndex()
    {
        var source = new TextSource("test.mist", "a\r\n\U0001F600\r");
        var identity = new SourceIdentity(source);
        var cache = typeof(TextSource).GetField("lineStarts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Null(cache.GetValue(source));

        var first = identity.Text.ToLinePositionSpan(new SourceSpan(2, 3));
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 3), new LinePosition(2, 3)), first);
        var index = Assert.IsType<int[]>(cache.GetValue(source));

        var second = source.ToLinePositionSpan(new SourceSpan(6, 0));
        Assert.Equal(new LinePositionSpan(new LinePosition(3, 1), new LinePosition(3, 1)), second);
        Assert.Same(index, cache.GetValue(source));
        Assert.Same(source, identity.Text);
    }
}