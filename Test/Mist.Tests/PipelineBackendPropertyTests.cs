using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Lexing.Contracts;
using Mist.Parsing.Contracts;
using Mist.Tests.Helpers;

namespace Mist.Tests;

public class PipelineBackendPropertyTests
{
    [Fact]
    [Trait("Tier", "4")]
    public void PipelineShortCircuit_LexErrorSkipsParser()
    {
        var errorLexer = new ErrorLexer();
        var parser = new RecordingParser();

        var standard = new SourceText("cached.mist", "namespace Standard; public class Item { }");
        var cached = new CompilationUnit(standard, "Standard", "lib") { IsStdlib = true };
        var root = ParsedSyntax.Parse(standard.Contents, Generated.MistParser.WithPositions.ParseCompilationUnit);
        var cache = new StdlibParseCache();
        cache.Offer(1, [new TokenStream(standard, [])], [root]);
        var driver = new CompilerDriver(errorLexer, parser, cache, ambientTypes: _ => StubAmbientTypeSource.Instance);

        var rejected = new CompilationUnit(new SourceText("test.mist", "bad"), "TestProject", "root");
        var accepted = new CompilationUnit(new SourceText("other.mist", "good"), "TestProject", "root");
        var diagnostics = new DiagnosticBag();

        var parsed = driver.LexAndParse(new MistCompilation([cached, rejected, accepted]), diagnostics);

        Assert.Same(root, parsed.Units[0].Ast);
        Assert.Same(accepted.Source, Assert.Single(parser.Parsed).Source);
        var failure = Assert.Single(diagnostics.Admitted);
        Assert.Equal(PipelineStage.Lexing, failure.Stage);
        Assert.Equal(rejected.Source.Path, failure.Location.Path);
    }

    private sealed class RecordingParser : IParser
    {
        public List<TokenStream> Parsed { get; } = [];

        public ParseResult Parse(TokenStream tokens, DiagnosticBag diagnostics)
        {
            Parsed.Add(tokens);
            return new ParseResult(tokens.Source, tokens, null, []);
        }
    }

    private sealed class ErrorLexer : ILexer
    {
        public TokenStream Lex(SourceText source, DiagnosticBag diagnostics)
        {
            if(source.Path == "other.mist")
            {
                return new TokenStream(source, []);
            }

            diagnostics.Add(DiagnosticFixtures.Occurrence("MIST0120",
                DiagnosticSeverity.Error,
                PipelineStage.Lexing,
                "Simulated lex error for testing",
                new LinePositionSpan(new LinePosition(1, 1), new LinePosition(1, 2)),
                source.Path,
                null));

            return new TokenStream(source, ImmutableArray<Storm.Runtime.Token>.Empty);
        }
    }
}