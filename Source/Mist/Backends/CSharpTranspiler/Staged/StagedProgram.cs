using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Check;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Declarations;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;

namespace Mist.Backends.CSharpTranspiler.Staged;

internal static class StagedProgram
{
    public static ClosedProgram Build(MistAssembly project, AnalysisHandoff analysis,
        StagedCensus? census = null, IEnumerable<MistAssembly>? assemblies = null)
    {
        var entry = EntryPointSelection.Of(project) switch
        {
            EntryPointSelection.Main main => project.EntryPoints.Single(method => method.DeclaringType?.FullyQualifiedName == main.Class),
            EntryPointSelection.None => null,
            _ when census is not null => CensusRoots.RefusedEntry(project, census),
            _ => throw new UnsupportedConstructException("top-level statements or an unresolved entry point"),
        };
        var units = census is null ? project.CompilationUnits : CensusRoots.Units(project, assemblies ?? [project], census);
        if(census is null && units.Any(unit => unit.Extensions.Count > 0))
        {
            throw new UnsupportedConstructException("extension blocks");
        }

        var closings = new ValueClosings();
        var closure = new CloseDeclarations(signature => BodyCheck.Lower(bodyRequest(signature)), census,
            (signature, refusals) => refusals.Attempt(() => BodyLowering.Inspect(bodyRequest(signature), refusals)), analysis.Overrides, closings);
        return closure.From(entry, units.SelectMany(unit => unit.Types));

        BodyRequest bodyRequest(ClosedSignature signature)
        {
            return analysis.Request(signature.Key.Declaration, signature.Closing) with
            {
                Receiver = signature.Key.Owner,
                Writer = signature.Writer,
                Values = closings,
            };
        }
    }
}