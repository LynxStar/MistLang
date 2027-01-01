using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.Common.Diagnostics;
using Mist.Driver.Generators;
using Mist.ProgramModel.Contracts;

namespace Mist.Driver.Contracts;

/// <param name="GlobalUsings">Lets an in-process test supply global usings without a mist.toml on disk.</param>
/// <param name="RuntimeIdentifier">The runtime identifier named by <c>--rid</c>; <see langword="null"/> derives it from the host and the platform.</param>
public sealed record CompilerOptions(
    string ProjectFolder,
    ImmutableArray<string> SourcePaths,
    BackendId Backend,
    string OutputDirectory,
    string BinDirectory,
    string ProjectName,
    string NamespaceRoot,
    string? EntryPoint = null,
    ImmutableArray<string> GlobalUsings = default,
    ImmutableArray<NuGetPackageReference> Packages = default,
    ImmutableArray<FrameworkReference> FrameworkReferences = default,
    string TargetFramework = "net10.0",
    bool VerboseResolution = false,
    ImmutableArray<CsprojProperty> CsprojProperties = default,
    ProjectOutputType OutputType = ProjectOutputType.Executable,
    PipelineMode Pipeline = PipelineMode.Standard,
    TargetPlatform? Platform = null,
    string? RuntimeIdentifier = null)
{
    internal static IEmittedConversions StandardConversions { get; } = new CSharpConversions();

    internal IEmittedConversions EmittedConversions { get; init; } = StandardConversions;

    public DiagnosticOperation? DiagnosticOperation { get; init; }

    public ProjectConfiguration? Configuration { get; init; }

    public ImmutableDictionary<string, ImmutableArray<ResolvedProjectReference>> GeneratedProjects { get; init; }
        = ImmutableDictionary<string, ImmutableArray<ResolvedProjectReference>>.Empty;

    internal GeneratorServices? GeneratorServices { get; init; }
    public bool WarnOnMissingTestFrameworkPackage { get; init; }

    public TargetPlatform EffectivePlatform => Platform ?? TargetPlatforms.Host;

    /// <summary>
    /// Assemblies handed to the compiler directly rather than resolved from a declaration. No manifest
    /// can name one, so only a test supplying its own interop fixture sets this.
    /// </summary>
    internal ImmutableArray<string> AssemblyPaths { get; init; } = [];
}