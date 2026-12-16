using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

/// <summary>
/// <see cref="ProgramModelDiagnostics.DuplicateAssemblyName"/> over source-bearing assemblies. The driver
/// supplies each referenced project's name and canonical manifest path; which manifest field it reads the
/// name from is the driver's concern, not this check's.
/// </summary>
public sealed class AssemblyNameUniquenessTests
{
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\work" : "/work";

    [Fact]
    [Trait("Tier", "1")]
    public void TwoReferencedProjectsSharingANameAreReportedOnceAtTheSecondProjectsManifest()
    {
        var first = Manifest("First");
        var second = Manifest("Second");

        var diagnostics = ValidateAssemblyNames(
            new MistAssembly("Left", MistAssemblyKind.Reference, first) { AssemblyName = "Shared" },
            new MistAssembly("Right", MistAssemblyKind.Reference, second) { AssemblyName = "Shared" });

        var duplicate = Assert.Single(diagnostics, d => d.Number.Value == "MIST0384");
        Assert.Equal(DiagnosticSeverity.Error, duplicate.Severity);
        Assert.Equal(new ProjectLocation(second, null), duplicate.Location);
        Assert.Equal(new NameValue("Shared"), Assert.Single(duplicate.Arguments));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReferencedProjectNamedLikeTheCompiledProjectIsReportedAtTheReferencesManifest()
    {
        var reference = Manifest("Other");

        var diagnostics = ValidateAssemblyNames(
            new MistAssembly("App", MistAssemblyKind.Self, Manifest("App")),
            new MistAssembly("Other", MistAssemblyKind.Reference, reference) { AssemblyName = "App" });

        var duplicate = Assert.Single(diagnostics, d => d.Number.Value == "MIST0384");
        Assert.Equal(new ProjectLocation(reference, null), duplicate.Location);
        Assert.Equal(new NameValue("App"), Assert.Single(duplicate.Arguments));
    }

    /// <summary>
    /// The standard library is source-bearing, so a project named after it collides with it. It is
    /// registered after the compiled project and has no manifest, so the finding has nowhere to point.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void ACompiledProjectNamedStandardCollidesWithTheStandardLibraryWhichHasNoManifest()
    {
        var diagnostics = ValidateAssemblyNames(
            new MistAssembly(MistAssembly.StandardName, MistAssemblyKind.Self, Manifest("App")),
            new MistAssembly(MistAssembly.StandardName, MistAssemblyKind.Standard));

        var duplicate = Assert.Single(diagnostics, d => d.Number.Value == "MIST0384");
        Assert.Equal(new Absent(AbsenceReason.Unavailable), duplicate.Location);
        Assert.Equal(new NameValue(MistAssembly.StandardName), Assert.Single(duplicate.Arguments));
    }

    /// <summary>
    /// Control for the cases above: a project is identified by its canonical manifest path, so one
    /// project recorded twice is one assembly, and distinct names never collide.
    /// </summary>
    [Fact]
    [Trait("Tier", "2")]
    public void OneProjectRecordedTwiceAndDistinctlyNamedProjectsReportNothing()
    {
        var shared = Manifest("Shared");
        var other = Manifest("Other");
        var options = new CompilerOptions(
            ProjectFolder: Path.Combine(Root, "App"),
            SourcePaths: [],
            Backend: new BackendId("csharp"),
            OutputDirectory: Path.Combine(Root, "App", "out"),
            BinDirectory: Path.Combine(Root, "App", "bin"),
            ProjectName: "App",
            NamespaceRoot: "App");
        var compilation = new MistCompilation([])
        {
            Projects = [Project("Shared", shared), Project("Shared", shared), Project("Other", other)],
            HasStandardLibrary = true,
        };
        var diagnostics = new DiagnosticBag(PipelineStage.SemanticModelConstruction);

        var model = new Model();
        ProgramModelBuilder.RegisterAssemblies(model, compilation, options, diagnostics);

        Assert.Equal([shared, other], model.Assemblies.Where(assembly => assembly.Kind == MistAssemblyKind.Reference)
            .Select(assembly => assembly.ProjectPath));
        Assert.Empty(diagnostics.Admitted);
    }

    private static IReadOnlyList<Diagnostic> ValidateAssemblyNames(params MistAssembly[] assemblies)
    {
        var diagnostics = new DiagnosticBag(PipelineStage.SemanticModelConstruction);
        ProgramModelBuilder.ValidateUniqueAssemblyNames(assemblies, diagnostics);
        return diagnostics.Admitted;
    }

    private static MistProject Project(string name, string manifest)
    {
        return new MistProject("App", Path.GetDirectoryName(manifest)!, manifest) { AssemblyName = name };
    }

    private static string Manifest(string folder)
    {
        return Path.Combine(Root, folder, "mist.toml");
    }
}