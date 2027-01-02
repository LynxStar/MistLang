using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Lexing;
using Mist.Tests.Helpers;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using SourceText = Mist.Common.Source.SourceText;
using TokenKind = Mist.Generated.TokenKind;

namespace Mist.Tests.Lexing;

public sealed class StormLexerBridgeTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0, 1, null)]
    [InlineData(1, 0, null)]
    [InlineData(3, 1, null)]
    [InlineData(2, 3, null)]
    [InlineData(2, 2, 5)]
    [InlineData(1, 5, 4)]
    public void OnlyLineFeedsAdvanceTheLineAndOnlyFileLengthBoundsTheColumn(int line, int column, int? expected)
    {
        Assert.Equal(expected, StormLexerBridge.Offset("a", "a\rb\nc", null, line, column));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(null, true)]
    [InlineData("A.mist", false)]
    public void OnlyLocalEntriesTakeTheFirstMatchingError(string? path, bool local)
    {
        var source = new SourceText("a.mist", "##");
        var bag = new DiagnosticBag(PipelineStage.Lexing);
        var start = new LinePosition(1, 1);
        var first = new Token((int)TokenKind.Error, new SourceSpan(0, 1), start,
            new LinePosition(1, 2), TokenChannel.Default, "#");
        var second = new Token((int)TokenKind.Error, new SourceSpan(0, 2), start,
            new LinePosition(1, 3), TokenChannel.Default, "##");

        StormLexerDiagnostics.Report(source, "message", path, 1, 1, [first, second], bag);

        var finding = Assert.Single(bag.Admitted);
        if(local)
        {
            Assert.Equal(new StormEntryFrame(0, 1, "#"), Assert.Single(finding.Frames));
        }
        else
        {
            Assert.Equal(new FileOnly("A.mist"), finding.Location);
            Assert.Empty(finding.Frames);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SelectedBridgeTransfersTriviaAndReportsEveryErrorInOrder()
    {
        var target = typeof(StormLexerBridgeTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(target, typeof(StormLexerBridge).Assembly.GetName().Name);
        var source = new SourceText("mixed.mist", "x //a\n#@");
        var bag = new DiagnosticBag();

        var stream = LexedText.Scan(source, bag);

        Assert.Same(source, stream.Source);
        Assert.Equal(["x", " ", "//a", "\n", "#", "@", ""], stream.AllTokens.Select(token => token.Lexeme));
        Assert.Equal(["x", "#", "@", ""], stream.DefaultChannelTokens.Select(token => token.Lexeme));
        Assert.Equal(TokenKind.EndOfFile, (TokenKind)stream.AllTokens[^1].Kind);
        Assert.Equal(PipelineStage.Lexing, bag.Stage);
        Assert.Equal([new StormEntryFrame(6, 1, "#"), new StormEntryFrame(7, 1, "@")],
            bag.Admitted.Select(finding => Assert.IsType<StormEntryFrame>(Assert.Single(finding.Frames))));
        Assert.All(bag.Admitted, finding =>
        {
            Assert.Same(LexerDiagnostics.LexError, finding.Descriptor);
            Assert.Equal(PipelineStage.Lexing, finding.Stage);
            Assert.Same(source, Assert.IsType<SourceRange>(finding.Location).File.Text);
        });
    }
}