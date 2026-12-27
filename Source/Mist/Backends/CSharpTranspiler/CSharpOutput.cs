using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;

namespace Mist.Backends.CSharpTranspiler;

internal sealed record CSharpOutput(
    CompilerOptions Options,
    ImmutableArray<string> ReferencePaths,
    DiagnosticBag Diagnostics,
    ImmutableArray<ExternalAssembly> ExternalAssemblies,
    ImmutableArray<ComposedProject> ComposedProjects,
    ImmutableArray<string> RuntimeIdentifiers,
    ImmutableArray<RuntimeAsset> RuntimeAssets)
{
    public CompilerResult Compile(string? mainTypeName, IReadOnlyDictionary<string, DeclarationOrigin> origins, out int deployed)
    {
        deployed = 0;
        var binDir = Options.BinDirectory;
        _ = Directory.CreateDirectory(binDir);

        var compileResult = CSharpCompilationDriver.Compile(
            Options.OutputDirectory,
            binDir,
            Options.ProjectName,
            Diagnostics,
            emittedFileCount: origins.Count,
            mainTypeName: mainTypeName,
            additionalReferencePaths: ReferencePaths,
            outputType: Options.OutputType,
            externalAssemblies: ExternalAssemblies,
            composedProjects: ComposedProjects,
            declarationOrigins: origins,
            frameworkReferences: Options.FrameworkReferences,
            runtimeIdentifiers: RuntimeIdentifiers,
            runtimeAssets: RuntimeAssets,
            allowEmptyLibrary: Options.Pipeline == PipelineMode.Staged);

        if(!compileResult.Succeeded)
        {
            return new CompilerResult(false, null, Diagnostics.ToImmutableArray(), compileResult.Native);
        }

        deployed = compileResult.RuntimeAssetsDeployed;
        return new CompilerResult(true, compileResult.PrimaryArtifactPath, Diagnostics.ToImmutableArray(), compileResult.Native);
    }
}