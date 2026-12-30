using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Tests.Helpers;

namespace Mist.Tests.Driver;

[Trait("Tier", "4")]
public sealed class EntryPointManifestSeamTests : IDisposable
{
    private const string TwoMains = """
        namespace {0};

        public class A
        {{
            public static void Main() {{ }}
        }}

        public class B
        {{
            public static void Main() {{ }}
        }}
        """;

    private readonly string scratchDir = Path.Combine(Path.GetTempPath(), "mist-entry-seam-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if(Directory.Exists(scratchDir))
        {
            Directory.Delete(scratchDir, recursive: true);
        }
    }

    [Fact]
    public void TheCompiledProjectsSetting_ChoosesAmongItsMainsAllTheWayToRoslyn()
    {
        var app = CreateProject("App", "name = \"App\"\nentry_point = \"App.B\"", string.Format(TwoMains, "App"));

        var result = Compile(app, entryPoint: "App.B");

        Assert.True(result.Succeeded, Errors(result));
    }

    [Fact]
    public void AReferencedProjectsSettingAndOutputType_AreReadFromItsOwnManifest()
    {
        _ = CreateProject("Lib", "name = \"Lib\"\nentry_point = \"Lib.B\"", string.Format(TwoMains, "Lib"));
        _ = CreateProject("Kit", "name = \"Kit\"\noutput_type = \"library\"", string.Format(TwoMains, "Kit"));
        var app = CreateProject(
            "App",
            """
            name = "App"

            [references]
            Lib = { path = "../Lib" }
            Kit = { path = "../Kit" }
            """,
            "namespace App; public class Program { public static void Main() { } }");

        PipelineInput? observedInput = null;
        var result = new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser()).Compile(Options(app, null), input =>
        {
            observedInput = input;
            return new CompilerResult(!input.Diagnostics.HasErrors, null, input.Diagnostics.ToImmutableArray());
        });

        Assert.True(result.Succeeded, Errors(result));
        Assert.NotNull(observedInput);
        var lib = Assert.Single(observedInput.Compilation.Projects, p => p.Name == "Lib");
        Assert.Equal("Lib.B", lib.EntryPoint);
        Assert.Equal(ProjectOutputType.Executable, lib.OutputType);
        var kit = Assert.Single(observedInput.Compilation.Projects, p => p.Name == "Kit");
        Assert.Null(kit.EntryPoint);
        Assert.Equal(ProjectOutputType.Library, kit.OutputType);
        Assert.All(observedInput.Compilation.Projects, project =>
        {
            var unit = Assert.Single(observedInput.Compilation.Units, unit => unit.OriginProjectPath == project.CanonicalTomlPath);
            Assert.Equal(project.Name, unit.NamespaceRoot);
            Assert.Equal(project.ProjectFolder, unit.ProjectFolder);
            Assert.Equal(Path.Combine(project.ProjectFolder, "Program.mist"), unit.Source.Path);
            Assert.NotNull(unit.Ast);
        });
    }

    [Fact]
    public void StatementsWithNoSetting_AreTheEntryPointRoslynFindsByItself()
    {
        var app = CreateProject("App", "name = \"App\"", "namespace App; var answer = 42;");

        var result = Compile(app, entryPoint: null);

        Assert.True(result.Succeeded, Errors(result));
    }

    private string CreateProject(string name, string manifest, string source)
    {
        var projectDir = Path.Combine(scratchDir, name);
        _ = Directory.CreateDirectory(projectDir);
        File.WriteAllText(Path.Combine(projectDir, "mist.toml"), manifest);
        File.WriteAllText(Path.Combine(projectDir, "Program.mist"), source);
        return projectDir;
    }

    private static CompilerResult Compile(string projectDir, string? entryPoint)
    {
        var driver = new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser(), ambientTypes: _ => StubAmbientTypeSource.Instance);
        return driver.Compile(Options(projectDir, entryPoint));
    }

    private static CompilerOptions Options(string projectDir, string? entryPoint)
    {
        var name = Path.GetFileName(projectDir);

        return new CompilerOptions(
            ProjectFolder: projectDir,
            SourcePaths: ImmutableArray.Create(Path.Combine(projectDir, "Program.mist")),
            Backend: new BackendId("csharp"),
            OutputDirectory: Path.Combine(projectDir, "out"),
            BinDirectory: Path.Combine(projectDir, "bin"),
            ProjectName: name,
            NamespaceRoot: name,
            EntryPoint: entryPoint);
    }

    private static string Errors(CompilerResult result)
    {
        return string.Join("\n", result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => $"  {d.Number.Value}: {d.Message}"));
    }
}