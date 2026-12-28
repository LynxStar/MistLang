using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.Staged;
using Mist.Backends.CSharpTranspiler.Staged.Cleanup;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Printing;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.Backends.CSharpTranspiler.Staged.Safety;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.Backends.CSharpTranspiler.Staged.Tree;
using Mist.Backends.CSharpTranspiler.Staged.Waits;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Driver;

internal static class StagedEmission
{
    public static Emission Emit(FlowGraphs flowGraphs, Model model, PipelineInput input, string? censusPath, SlotRefinements refinements)
    {
        var diagnostics = input.Diagnostics;
        var facts = new ProgramFacts(model, flowGraphs, refinements);
        if(facts.EscapingRebind() is { } rebind)
        {
            diagnostics.ReportAtNodeTyped(ProgramAnalysisDiagnostics.RefRebindEscapes, rebind.Source.Node, null, new NameValue(rebind.Local!.Name));
            return new Emission(new CompilerResult(false, null, diagnostics.ToImmutableArray()), 0);
        }

        diagnostics.Stage = PipelineStage.Backend;
        try
        {
            var analysis = new AnalysisHandoff(model, facts);
            var census = string.IsNullOrEmpty(censusPath) ? null : new StagedCensus();
            var closed = StagedProgram.Build(model.SelfAssembly!, analysis, census, model.Assemblies);
            var analyzed = WaitAnalysis.Run(closed, analysis.Facts.Waits(closed));
            if(census is not null)
            {
                StagedCensusReport.Write(censusPath!, census, analyzed);
                return new Emission(new CompilerResult(true, null, diagnostics.ToImmutableArray()), 0);
            }

            var representation = Representation.Choose(analyzed, facts.ReadonlyReceivers());
            var safe = WaitSafety.Check(representation);
            var units = model.SelfAssembly!.CompilationUnits;
            var paths = units.SelectMany(unit => unit.Types.Select(type => (type, unit.SourcePath)))
                .ToDictionary(pair => pair.type, pair => pair.SourcePath);
            if(closed.Entry is { Declaration: { IsTopLevelProgram: true, DeclaringType: { } entry } }
                && units.FirstOrDefault(unit => unit.HasTopLevelStatements) is { } topLevel)
            {
                paths[entry] = topLevel.SourcePath;
            }

            var tree = TreeBuilder.Build(safe, paths);
            var cleaned = TreeCleanup.Run(tree);
            var sources = StagedLocale.Add(SourcePrinter.Print(cleaned), input.Options.EffectivePlatform, input.Options.OutputType, StagedLocale.Runtime);
            return Compile(sources, input, model.Assemblies.Any(assembly => assembly.EntryPoints.Count > 0));
        }
        catch(StorageDiagnosticException refusal)
        {
            refusal.Report(diagnostics);
            return new Emission(new CompilerResult(false, null, diagnostics.ToImmutableArray()), 0);
        }
        catch(UnsupportedConstructException unsupported)
        {
            diagnostics.ReportTyped(BackendDiagnostics.UnsupportedStagedConstruct, new Absent(AbsenceReason.Unavailable), new TextValue(unsupported.Message));
            return new Emission(new CompilerResult(false, null, diagnostics.ToImmutableArray()), 0);
        }
    }

    private static Emission Compile(Sources sources, PipelineInput input, bool carriesEntryPoint)
    {
        var options = input.Options;
        var directory = options.OutputDirectory;
        _ = Directory.CreateDirectory(directory);
        var origins = new Dictionary<string, DeclarationOrigin>();
        foreach(var file in sources.Files)
        {
            var path = Path.Combine(directory, file.Name);
            File.WriteAllText(path, file.Content);
            origins.Add(path, file.Origin);
        }

        var project = ProjectFileEmitter.Emit(options, carriesEntryPoint, sources.MainType);
        File.WriteAllText(Path.Combine(directory, $"{options.ProjectName}.csproj"), project);
        var output = new CSharpOutput(options, input.ResolvedAssemblyPaths, input.Diagnostics,
            input.ExternalAssemblies, input.ComposedProjects, input.RuntimeIdentifiers, input.RuntimeAssets);
        var result = output.Compile(sources.MainType, origins, out var deployed);
        var files = sources.Files.Where(file => file.Origin.SourcePath is not null)
            .GroupBy(file => file.Origin.SourcePath!, file => Path.Combine(directory, file.Name))
            .ToImmutableDictionary(group => group.Key, group => group.ToImmutableArray());
        return new Emission(result with { EmittedPathsBySource = files }, origins.Count, deployed);
    }
}