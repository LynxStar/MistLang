using System.Collections.Immutable;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.Tests.Helpers;
using DiagnosticSeverity = Mist.Common.Diagnostics.DiagnosticSeverity;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
[Collection(WallClockCollection.Name)]
public sealed class StampRepresentationRuntimeBoundaryTests : ProgramModelProbe
{
    private readonly string emitted = Path.Combine(Path.GetTempPath(), "mist-stamp-representation-" + Guid.NewGuid().ToString("N"));

    public StampRepresentationRuntimeBoundaryTests()
        : base("MistStampRepresentation_")
    {
    }

    protected override string Fixtures { get; } = """
        public struct Ring<N:int>
        {
            public int Cap() { return N; }
        }

        public struct Other
        {
            public int V = 6;
        }

        public struct Box<T> where T : new()
        {
            public T Value() { return new T(); }
        }

        public class Blank
        {
            public static Array<P, 1> Make<P>() where P : stampable { return new P[1]; }
        }

        public class Probe
        {
            public static Array<Box<T>, 1> Use<T>() where T : new() { return Blank.Make<Box<T>>(); }

            public static int Run()
            {
                Box<Ring<15>>[] rings = Use<Ring<15>>();
                Box<Other>[] others = Blank.Make<Box<Other>>();
                return rings[0].Value().Cap() * 100 + others[0].Value().V * 10 + Blank.Make<int>().Length;
            }
        }
        """;

    protected override string Preamble { get; } = "";

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if(disposing && Directory.Exists(emitted))
        {
            Directory.Delete(emitted, recursive: true);
        }
    }

    [Fact]
    public void ModelToEmitterToRoslynToRuntime_StampsAnArrayOfStructsKeepingTheirConstructionFactory()
    {
        var texts = Transpile();
        var compilation = CSharpCompilation.Create(
            "StampRepresentation_" + Guid.NewGuid().ToString("N"),
            texts.Select(text => CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))),
            CSharpCompilationDriver.CoreReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);

        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(found => found.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)));

        stream.Position = 0;
        var context = new AssemblyLoadContext("StampRepresentation", isCollectible: true);

        try
        {
            var run = context.LoadFromStream(stream).GetType("Probe.Probe")!.GetMethod("Run")!;
            Assert.Equal(1561, run.Invoke(null, null));
        }
        finally
        {
            context.Unload();
        }
    }

    private List<string> Transpile()
    {
        var model = Build($"using Standard;\nnamespace Probe;\n{Fixtures}", out var built);
        Assert.Empty(built.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var options = new CompilerOptions(
            ProjectFolder: emitted,
            SourcePaths: ImmutableArray.Create("Program.mist"),
            Backend: new BackendId("csharp"),
            OutputDirectory: emitted,
            BinDirectory: Path.Combine(emitted, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);
        var startup = new CSharpEmitterV2(model, options, [], diagnostics, _ => null).Transpile();

        Assert.True(startup is not null, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));

        return [.. Directory.EnumerateFiles(emitted, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText)];
    }
}