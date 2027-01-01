using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Driver.Contracts;
using Mist.Lexing.Contracts;
using Mist.Parsing.Contracts;
using SnippetEmitter;

namespace Mist.Tests.Tools;

[Trait("Tier", "2")]
public sealed class SnippetCompilerEntryPointFallbackTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("mist-snippet-fallback-");

    [Fact]
    public void MissingEntryPointIsRetriedOnceAsLibraryAndItsOutputEmitted()
    {
        var driver = new ScriptedDriver(
            _ => Failed(Error(EntryPointDiagnostics.MissingEntryPoint, new NameValue("Snippet"))),
            options => Succeeded(options, "Greeter.cs", "// library"));

        var result = Compile("Greeter.mist", driver);

        Assert.Equal("", result.Errors);
        Assert.Equal("// library", result.Emitted);
        Assert.Equal(2, result.Attempts);
        Assert.Equal(2, driver.Calls.Count);
        Assert.Equal(ProjectOutputType.Executable, driver.Calls[0].OutputType);
        Assert.Equal(driver.Calls[0] with { OutputType = ProjectOutputType.Library }, driver.Calls[1]);
    }

    [Fact]
    public void SourceMappingIncludesTheEntryAndAllCopiesButNoCompanion()
    {
        var driver = new ScriptedDriver(options =>
        {
            var directory = options.OutputDirectory;
            _ = Directory.CreateDirectory(directory);
            var entry = Path.Combine(directory, "__MistEntry.g.cs");
            var copy = Path.Combine(directory, "Box_Of_Int32.g.cs");
            File.WriteAllText(entry, "entry");
            File.WriteAllText(copy, "copy");
            File.WriteAllText(Path.Combine(directory, "ACompanion.g.cs"), "other");
            var result = new CompilerResult(true, null, []);
            return result with { EmittedPathsBySource = result.EmittedPathsBySource.Add(options.SourcePaths[0], [copy, entry]) };
        });

        var result = Compile("Boxes.mist", driver);

        Assert.Equal($"copy{Environment.NewLine}entry", result.Emitted);
    }

    [Fact]
    public void FirstSuccessIsNotRetried()
    {
        var driver = new ScriptedDriver(options => Succeeded(options, "Program.cs", "// executable"));

        var result = Compile("Program.mist", driver);

        Assert.Equal("", result.Errors);
        Assert.Equal("// executable", result.Emitted);
        Assert.Equal(1, result.Attempts);
        _ = Assert.Single(driver.Calls);
    }

    [Fact]
    public void OtherFailureIsNotRetriedAndReportsItsFirstThreeErrors()
    {
        var driver = new ScriptedDriver(_ => Failed(
            DiagnosticFactory.Create(ParserDiagnostics.ParseStub, new Absent(AbsenceReason.Unavailable), PipelineStage.Parsing, []).Occurrence,
            Error(ParserDiagnostics.ParseError, new TextValue("first")),
            Error(ParserDiagnostics.ParseError, new TextValue("second")),
            Error(ParserDiagnostics.ParseError, new TextValue("third")),
            Error(ParserDiagnostics.ParseError, new TextValue("fourth"))));

        var result = Compile("Broken.mist", driver);

        Assert.Null(result.Emitted);
        Assert.Equal(1, result.Attempts);
        _ = Assert.Single(driver.Calls);
        var lines = result.Errors.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("  FAILED: ", lines[0]);
        Assert.EndsWith("Broken.mist", lines[0]);
        Assert.Equal(["    MIST0122: first", "    MIST0122: second", "    MIST0122: third"], lines[1..]);
    }

    public void Dispose()
    {
        root.Delete(recursive: true);
    }

    private SnippetResult Compile(string name, ScriptedDriver driver)
    {
        var path = Path.Combine(root.FullName, name);
        File.WriteAllText(path, "");
        var frontend = new EmptyFrontend();
        return new SnippetCompiler(frontend, frontend, driver).Compile(path);
    }

    private static Diagnostic Error(MistDiagnostic descriptor, SlotValue argument)
    {
        return DiagnosticFactory.Create(descriptor, new Absent(AbsenceReason.Unavailable), PipelineStage.Analysis, [argument]).Occurrence;
    }

    private static CompilerResult Failed(params Diagnostic[] diagnostics)
    {
        return new CompilerResult(false, null, [.. diagnostics]);
    }

    private static CompilerResult Succeeded(CompilerOptions options, string fileName, string text)
    {
        var assemblyDirectory = Directory.CreateDirectory(Path.Combine(options.OutputDirectory, options.ProjectName));
        File.WriteAllText(Path.Combine(assemblyDirectory.FullName, fileName), text);
        return new CompilerResult(true, null, []);
    }

    private sealed class ScriptedDriver(params Func<CompilerOptions, CompilerResult>[] responses) : ICompilerDriver
    {
        public List<CompilerOptions> Calls { get; } = [];

        public CompilerResult Compile(CompilerOptions options)
        {
            Calls.Add(options);
            return responses[Calls.Count - 1](options);
        }
    }

    private sealed class EmptyFrontend : ILexer, IParser
    {
        public TokenStream Lex(SourceText source, DiagnosticBag diagnostics)
        {
            return new TokenStream(source, []);
        }

        public ParseResult Parse(TokenStream tokens, DiagnosticBag diagnostics)
        {
            return new ParseResult(tokens.Source, tokens, null, []);
        }
    }
}