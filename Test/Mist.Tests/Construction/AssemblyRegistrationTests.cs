using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Construction;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class AssemblyRegistrationTests
{
    [Fact]
    public void EmptyCompilationImportsDoNotFallBackToOptionImports()
    {
        var compilation = new MistCompilation([]) { GlobalUsings = [], HasStandardLibrary = true };
        var options = new CompilerOptions("App", [], BackendId.CSharp, "out", "bin", "App", "App", GlobalUsings: ["Standard"]);

        var model = Register(compilation, options);

        Assert.NotNull(model.SelfAssembly);
        Assert.Empty(model.SelfAssembly.GlobalUsings);
    }

    [Fact]
    public void ReferencedProjectsKeepTheirOwnEntryPointAndLibraryFlag()
    {
        var lib = new MistProject("Lib", "Lib", "Lib/mist.toml") { EntryPoint = "Lib.B" };
        var kit = new MistProject("Kit", "Kit", "Kit/mist.toml") { OutputType = ProjectOutputType.Library };
        var compilation = new MistCompilation([]) { Projects = [lib, kit] };
        var options = new CompilerOptions("App", [], BackendId.CSharp, "out", "bin", "App", "App");

        var model = Register(compilation, options);

        var executable = model.FindReferenceAssembly(lib.CanonicalTomlPath);
        Assert.NotNull(executable);
        Assert.Equal("Lib.B", executable.EntryPointSetting);
        Assert.False(executable.IsLibrary);
        var library = model.FindReferenceAssembly(kit.CanonicalTomlPath);
        Assert.NotNull(library);
        Assert.Null(library.EntryPointSetting);
        Assert.True(library.IsLibrary);
    }

    private static Model Register(MistCompilation compilation, CompilerOptions options)
    {
        var model = new Model();
        var diagnostics = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        ProgramModelBuilder.RegisterAssemblies(model, compilation, options, diagnostics);
        Assert.Empty(diagnostics.Admitted);
        return model;
    }
}