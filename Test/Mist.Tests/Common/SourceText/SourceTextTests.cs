using Mist.Common.Source;

namespace Mist.Tests.Common.SourceText;

public class SourceTextTests
{
    [Trait("Tier", "1")]
    [Theory]
    [InlineData("hello world", 6, 5, "world")]
    [InlineData("abc", 0, 3, "abc")]
    public void GetSpan_ReturnsRequestedSlice(string text, int start, int length, string expected)
    {
        var source = new Mist.Common.Source.SourceText("test.mist", text);
        var span = new SourceSpan(start, length);

        var result = source.GetSpan(span);

        Assert.Equal(expected, result.ToString());
    }

    [Trait("Tier", "1")]
    [Fact]
    public void GetSpan_EmptySpan_ReturnsEmpty()
    {
        var source = new Mist.Common.Source.SourceText("test.mist", "hello");
        var span = new SourceSpan(0, 0);

        var result = source.GetSpan(span);

        Assert.True(result.IsEmpty);
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData("hello world", 6, 5, 1, 7, 1, 12)]
    [InlineData("line1\nline2\nline3", 6, 5, 2, 1, 2, 6)]
    [InlineData("ab\ncd\nef", 1, 3, 1, 2, 2, 2)]
    [InlineData("", 0, 0, 1, 1, 1, 1)]
    [InlineData("abc\ndef", 6, 1, 2, 3, 2, 4)]
    [InlineData("ab\r\ncd", 4, 2, 2, 1, 2, 3)]
    public void ToLinePositionSpan_MapsBothEndpoints(string text, int start, int length, int startLine, int startColumn, int endLine, int endColumn)
    {
        var source = new Mist.Common.Source.SourceText("test.mist", text);
        var span = new SourceSpan(start, length);

        var lps = source.ToLinePositionSpan(span);

        Assert.Equal(new LinePosition(startLine, startColumn), lps.Start);
        Assert.Equal(new LinePosition(endLine, endColumn), lps.End);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ToLinePositionSpan_ZeroWidthAtEndOfFileAfterTerminalCarriageReturn()
    {
        var source = new Mist.Common.Source.SourceText("test.mist", "abc\r");
        var eof = new SourceSpan(4, 0);
        var expected = new LinePosition(2, 1);

        Assert.Equal(new LinePositionSpan(expected, expected), source.ToLinePositionSpan(eof));
    }

    [Trait("Tier", "1")]
    [Fact]
    public void SourceSpan_End_IsStartPlusLength()
    {
        var span = new SourceSpan(10, 5);
        Assert.Equal(15, span.End);
    }
}