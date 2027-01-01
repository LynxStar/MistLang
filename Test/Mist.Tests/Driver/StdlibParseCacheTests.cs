using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Lexing;
using Mist.Lexing.Contracts;
using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Driver;

public sealed class StdlibParseCacheTests
{
    [Fact]
    [Trait("Tier", "4")]
    public void ARejectedStandardLibraryDoesNotPoisonTheNextParse()
    {
        var cache = new StdlibParseCache();
        var diagnostics = new DiagnosticBag();
        var whole = StdlibLoader.LoadFor(diagnostics);
        Assert.NotEmpty(whole);
        var compilation = new MistCompilation(whole);
        var rejected = new DiagnosticBag();
        _ = CreateDriver(new RejectingLexer(), cache).LexAndParse(compilation, rejected);
        Assert.True(rejected.HasErrors);
        Assert.Null(cache.TryGet(whole.Length));

        var parsed = CreateDriver(new MistLexer(), cache).LexAndParse(compilation, diagnostics);

        Assert.Equal(whole.Length, cache.TryGet(whole.Length)?.Asts.Length);
        Assert.All(parsed.Units, unit => Assert.NotNull(unit.Ast));
        Assert.DoesNotContain(diagnostics.Admitted, d => d.Stage == PipelineStage.Parsing);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TryGet_ForAStdlibOfAnotherSize_ReturnsNothing()
    {
        var cache = new StdlibParseCache();
        cache.Offer(0, ImmutableArray<TokenStream>.Empty, ImmutableArray<Storm.Runtime.SyntaxNode>.Empty);

        Assert.Null(cache.TryGet(1));
    }

    private static CompilerDriver CreateDriver(ILexer lexer, StdlibParseCache cache)
    {
        return new CompilerDriver(lexer, new MistParser(), cache, ambientTypes: _ => StubAmbientTypeSource.Instance);
    }

    private sealed class RejectingLexer : ILexer
    {
        public TokenStream Lex(SourceText source, DiagnosticBag diagnostics)
        {
            diagnostics.Add(DiagnosticFixtures.Occurrence("TEST_LEX_REJECTED",
                DiagnosticSeverity.Error,
                PipelineStage.Lexing,
                "Rejected by the test lexer",
                default,
                source.Path,
                null));
            return new TokenStream(source, ImmutableArray<Storm.Runtime.Token>.Empty);
        }
    }
}