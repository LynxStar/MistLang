using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class StoredListEmissionTests : IDisposable
{
    private const string Types = """
        public linear class Page { public Page() { } public void Drop() { } }
        public affine class Slip { public Slip() { } public void Drop() { } }
        public class Shelf
        {
            public List<string> Names { get; set; }
            public Shelf(List<string> names) { this.Names = names; }
            public static T Pass<T>(T value) { return value; }
            public static List<T> Echo<T>(List<T> items) { return items; }
        }
        public class Other { public class List<T> { public void Clear() { } } }
        """;

    private const string Clr = "System.Collections.Generic.List";

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-stored-list-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void EveryProjectionIsWrittenAsTheClrListOfItsElement()
    {
        var emitted = Emit("""
            var ints = new List<int>(); ints.Add(1); ints = Shelf.Echo<int>(ints);
            var page = new Page();
            var pages = new List<Page>();
            { var loans = new List<borrowed Page>(); loans.Add(page); }
            { var views = new List<readonly ref Page>(); views.Add(page); }
            """);

        Assert.Contains($"new {Clr}<int>()", emitted, StringComparison.Ordinal);
        Assert.Equal(4, emitted.Split($"new {Clr}<").Length - 1);
        Assert.Contains($"public {Clr}<string> Names", emitted, StringComparison.Ordinal);
        Assert.Contains($"public static {Clr}<T> Echo<T>({Clr}<T> items)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Listʹ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("enumerationToken", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var xs = new List<Page>(); xs.Clear();", true)]
    [InlineData("var xs = new List<Page>(); xs.Add(new Page()); xs.RemoveAt(0);", true)]
    [InlineData("var xs = new List<Slip>(); xs.Clear();", false)]
    [InlineData("var page = new Page(); { var xs = new List<borrowed Page>(); xs.Add(page); xs.Clear(); }", false)]
    [InlineData("var page = new Page(); { var xs = new List<readonly ref Page>(); xs.Add(page); xs.RemoveAt(0); }", false)]
    [InlineData("var xs = new List<int>(); xs.Clear();", false)]
    [InlineData("var xs = new Other.List<Page>(); xs.Clear();", false)]
    public void RemovalPassesTheReleaseOnlyAListThatOwesOneMakes(string statements, bool releases)
    {
        var emitted = Emit(statements);

        Assert.Equal(releases, emitted.Contains("class MistList", StringComparison.Ordinal));
    }

    private string Emit(string statements)
    {
        var diagnostics = new DiagnosticBag();
        using var ambient = AmbientProviderTestHelper.ProviderOver(diagnostics);
        var model = StandardModelProbe.Build(statements, out var binding, Types, ambient);
        Assert.DoesNotContain(binding, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var options = new CompilerOptions(
            ProjectFolder: outputDir,
            SourcePaths: ImmutableArray.Create("Probe.mist"),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: Path.Combine(outputDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);
        _ = new CSharpEmitterV2(model, options, [], diagnostics, typeof(object).Assembly.GetType).Transpile();

        Assert.DoesNotContain(diagnostics.ToImmutableArray(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return string.Join("\n", Directory.EnumerateFiles(outputDir, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
    }
}