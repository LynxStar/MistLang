using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Storm.SourceGenerator.Generator;

namespace Mist.StormIntegration.Tests;

public sealed class StormReference
{
    private const string OriginType = "Mist.Common.Source.NodeOrigin";

    public Assembly Assembly { get; } = Load();

    private static Assembly Load()
    {
        var parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "StormReference",
            [CSharpSyntaxTree.ParseText("namespace Mist.Common.Source; public abstract record NodeOrigin;", parse)],
            platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var driver = CSharpGeneratorDriver.Create(
            [new StormIncrementalGenerator().AsSourceGenerator()],
            [.. Directory.EnumerateFiles(Grammar(), "*.storm", SearchOption.AllDirectories).Select(path => new GrammarText(path))],
            parse,
            new OriginOptions());
        _ = driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var reported);
        Assert.Empty(reported);

        using var image = new MemoryStream();
        var emitted = generated.Emit(image);
        Assert.True(emitted.Success, string.Join('\n', emitted.Diagnostics));
        return Assembly.Load(image.ToArray());
    }

    private static string Grammar()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(folder.FullName, "Mist.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The test runs outside the repository tree.");
        }

        return Path.Combine(folder.FullName, "Source", "Mist", "Grammar");
    }

    private sealed class GrammarText(string path) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default)
        {
            return SourceText.From(File.ReadAllText(Path));
        }
    }

    private sealed class OriginOptions : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options();

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
        {
            return GlobalOptions;
        }

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
        {
            return GlobalOptions;
        }

        private sealed class Options : AnalyzerConfigOptions
        {
            private static readonly ImmutableDictionary<string, string> Values =
                ImmutableDictionary<string, string>.Empty.Add("build_property.StormNodeOriginType", OriginType);

            public override bool TryGetValue(string key, out string value)
            {
                return Values.TryGetValue(key, out value!);
            }
        }
    }
}