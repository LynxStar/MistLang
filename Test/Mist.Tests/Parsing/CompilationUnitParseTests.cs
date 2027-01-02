using System.Collections.Immutable;
using System.Reflection;
using Mist.Parsing;
using Mist.Tests.Helpers;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using SourceSpan = Storm.Runtime.SourceSpan;
using SourceText = Mist.Common.Source.SourceText;
using TokenKind = Mist.Generated.TokenKind;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class CompilationUnitParseTests
{
    [Theory]
    [InlineData("class A { }", "scan rooted|validate")]
    [InlineData("", "scan rooted|validate")]
    [InlineData("class A { }\n}", "scan rooted|recover 4|incomplete 12 '}'|validate")]
    [InlineData("class A {", "scan rooted|recover 3|incomplete 9 end of file|validate")]
    public void FindingsAreAskedForInOrderAndAnUnreadTokenIsNamed(string text, string expected)
    {
        var (_, calls) = Report(text, recovers: false);

        Assert.Equal(expected, string.Join('|', calls));
    }

    [Fact]
    public void ARecoveredFileIsNotAlsoReportedIncomplete()
    {
        var (_, calls) = Report("class A { }\n}", recovers: true);

        Assert.Equal(["scan rooted", "recover 4", "validate"], calls);
    }

    [Fact]
    public void WithoutAnEndOfFileTokenTheLastTokenIsContentAndTheDeepestPositionStaysInside()
    {
        var tokens = LexedText.DefaultTokens("class A {", "unit.mist");
        var parse = new CompilationUnitParse("unit.mist", "class A {", [.. tokens]);
        var host = new Host(false);

        parse.Read();
        parse.Report(host);

        Assert.Equal(["scan rooted", "recover 2", "incomplete 8 '{'", "validate"], host.Calls);
    }

    [Fact]
    public void AParseThatDidNotReturnIsStillScannedButNeitherMeasuredNorValidated()
    {
        var parse = new CompilationUnitParse("unit.mist", "class A {", Lexed("class A {"));
        var host = new Host(false);

        parse.Report(host);

        Assert.Null(parse.Root);
        Assert.Equal(["scan absent"], host.Calls);
    }

    [Fact]
    public void TheHostReceivesTheParsersOwnRootAndStream()
    {
        var (parse, _) = Report("using class;", recovers: false);

        Assert.Equal((int)TokenKind.IDENTIFIER, parse.Stream.DefaultChannelTokens[1].Kind);
        Assert.Equal(("unit.mist", "using class;"), (parse.Stream.Source.Path, parse.Stream.Source.Contents));
        Assert.Equal(new SourceSpan(0, 12), Assert.IsType<Generated.CompilationUnitNode>(parse.Root).Span);
    }

    [Fact]
    public void TheParserRunsOnTheSelectedTarget()
    {
        var target = typeof(CompilationUnitParseTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Type[] slice = [typeof(CompilationUnitParse), typeof(QualifiedNameTokens), typeof(ICompilationUnitHost)];

        Assert.All(slice, type => Assert.Equal(target, type.Assembly.GetName().Name));
        var compiler = typeof(MistParser).Assembly;
        Assert.All(slice, type => Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null));
    }

    private static (CompilationUnitParse Parse, List<string> Calls) Report(string text, bool recovers)
    {
        var parse = new CompilationUnitParse("unit.mist", text, Lexed(text));
        var host = new Host(recovers);
        parse.Read();
        parse.Report(host);
        Assert.Same(parse.Root, host.Validated);
        return (parse, host.Calls);
    }

    private static ImmutableArray<Token> Lexed(string text)
    {
        return LexedText.Scan(new SourceText("unit.mist", text), new DiagnosticBag()).AllTokens;
    }

    private sealed class Host(bool recovers) : ICompilationUnitHost
    {
        public List<string> Calls { get; } = [];

        public SyntaxNode? Validated { get; private set; }

        public void ReportEntry(DiagnosticEntry entry)
        {
            Calls.Add($"entry {entry.Message}");
        }

        public void ScanTokens(TokenStream stream, SyntaxNode? root)
        {
            Calls.Add(root is null ? "scan absent" : "scan rooted");
        }

        public bool RecoverIncomplete(int farthest)
        {
            Calls.Add($"recover {farthest}");
            return recovers;
        }

        public void ReportIncomplete(Token token, string described)
        {
            Calls.Add($"incomplete {token.Span.Start} {described}");
        }

        public void Validate(SyntaxNode root)
        {
            Calls.Add("validate");
            Validated = root;
        }
    }
}