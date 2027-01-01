using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Backend;
using Mist.Tests.Helpers;

namespace Mist.Tests.Driver;

[Trait("Tier", "4")]
public sealed class CompilerDriverExternalAssemblyTests : IDisposable
{
    private readonly string scratchDir = Path.Combine(Path.GetTempPath(), "mist-external-assembly-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if(Directory.Exists(scratchDir))
        {
            Directory.Delete(scratchDir, recursive: true);
        }
    }

    [Fact]
    public void TheDriverRegistersAnOptionAssemblyButTakesImportsFromTheManifest()
    {
        var fixture = SyntheticAssembly.Write(Path.Combine(scratchDir, "fixture"), "Widgets", "Widgets", "Widget");
        var app = CreateProject("""name = "App" """);

        var observed = Register(app, assemblyPaths: [fixture], globalUsings: ["Standard"]);

        Assert.Empty(observed.Compilation.GlobalUsings);
        Assert.Contains(fixture, observed.ResolvedAssemblyPaths);
        Assert.Empty(observed.ExternalAssemblies);
        Assert.Equal<ComposedProject>([new ComposedProject("App", Path.Combine(app, ProjectFileParser.FileName))], observed.ComposedProjects);
    }

    [Fact]
    public void AnAssemblyNamedInReferences_ReachesThePipelineAsAnExternalAssembly()
    {
        var fixture = SyntheticAssembly.Write(Path.Combine(scratchDir, "libs"), "Widgets", "Widgets", "Widget");
        var app = CreateProject("""
            name = "App"

            [references]
            Widgets = { path = "../libs/Widgets.dll" }
            """);

        var observed = Register(app, assemblyPaths: []);

        var external = Assert.Single(observed.ExternalAssemblies);
        Assert.Equal(("Widgets", fixture, ReferenceKind.Assembly), (external.Name, external.Path, external.Kind));
        Assert.Empty(external.Closure);
        Assert.Contains(fixture, observed.ResolvedAssemblyPaths);
    }

    private string CreateProject(string manifest)
    {
        var projectDir = Path.Combine(scratchDir, "App");
        _ = Directory.CreateDirectory(projectDir);
        File.WriteAllText(Path.Combine(projectDir, ProjectFileParser.FileName), manifest);
        return projectDir;
    }

    private static PipelineInput Register(string projectDir, ImmutableArray<string> assemblyPaths, ImmutableArray<string> globalUsings = default)
    {
        var driver = new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser());
        var options = new CompilerOptions(
            ProjectFolder: projectDir,
            SourcePaths: [],
            Backend: BackendId.CSharp,
            OutputDirectory: Path.Combine(projectDir, "out"),
            BinDirectory: Path.Combine(projectDir, "bin"),
            ProjectName: "App",
            NamespaceRoot: "App",
            GlobalUsings: globalUsings)
        {
            AssemblyPaths = assemblyPaths,
        };

        PipelineInput? observed = null;
        var result = driver.Compile(options, input =>
        {
            observed = input;
            using var provider = AmbientProviderTestHelper.ProviderOver(input.Diagnostics, [.. input.ResolvedAssemblyPaths]);
            var model = HandBuiltModel.CreateModel();
            AmbientProviderTestHelper.RegisterStandardTypes(model);
            provider.BuildAndRegister(model);
            var widget = Assert.IsType<ClassType>(model.FindQualifiedType("Widgets.Widget"));
            Assert.Contains(widget.ConstructorsList, constructor => constructor.ParametersList.Count == 0);
            Assert.Contains(widget.FieldsList, field => field.Name == "Answer" && field.Modifiers.IsStatic);
            return new CompilerResult(!input.Diagnostics.HasErrors, null, input.Diagnostics.ToImmutableArray());
        });

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.NotNull(observed);
        return observed;
    }
}