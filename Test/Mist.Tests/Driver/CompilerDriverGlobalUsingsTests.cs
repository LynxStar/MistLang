using Mist.Backends.Contracts;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Lexing;
using Mist.Parsing;
using Mist.ProgramModel.Construction;
using Mist.Tests.Helpers;

namespace Mist.Tests.Driver;

/// <summary>
/// The driver-to-binder seam for the root project's global usings. The program names <c>Console</c>
/// with no using of its own, so it binds only when the driver hands <c>Standard</c> to its unit.
/// </summary>
[Trait("Tier", "4")]
public sealed class CompilerDriverGlobalUsingsTests : IDisposable
{
    private const string Source = """
        namespace Probe;

        public class Program
        {
            public static void Main()
            {
                Console.WriteLine("reached");
            }
        }
        """;

    private readonly string scratchDir = Path.Combine(Path.GetTempPath(), "mist-gu-driver-" + Guid.NewGuid().ToString("N"));

    public CompilerDriverGlobalUsingsTests()
    {
        _ = Directory.CreateDirectory(scratchDir);
    }

    public void Dispose()
    {
        if(Directory.Exists(scratchDir))
        {
            try { Directory.Delete(scratchDir, recursive: true); } catch(IOException) { }
        }
    }

    [Fact]
    public void TheRootManifestsGlobalUsings_ReachItsOwnUnits()
    {
        File.WriteAllText(Path.Combine(scratchDir, "mist.toml"), "name = \"Probe\"\n\n[global_usings]\nnamespaces = [\"Standard\"]\n");
        var sourcePath = Path.Combine(scratchDir, "Program.mist");
        File.WriteAllText(sourcePath, Source);

        var options = new CompilerOptions(
            ProjectFolder: scratchDir,
            SourcePaths: [sourcePath],
            Backend: BackendId.CSharp,
            OutputDirectory: Path.Combine(scratchDir, "out"),
            BinDirectory: Path.Combine(scratchDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe");

        var driver = new CompilerDriver(new MistLexer(), new MistParser());
        var result = driver.Compile(options, input =>
        {
            Assert.Equal<string>(["Standard"], input.Compilation.GlobalUsings);
            var model = ProgramModelBuilder.Build(input.Compilation, input.Options, input.Diagnostics, StubAmbientTypeSource.Instance);
            Assert.NotNull(model);
            return new CompilerResult(!input.Diagnostics.HasErrors, null, input.Diagnostics.ToImmutableArray());
        });

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
    }
}