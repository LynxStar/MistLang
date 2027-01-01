using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Declarations;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramModel.Model;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ProgramClosure
{
    public static ClosedProgram Build(MistAssembly project, AnalysisHandoff analysis,
        EmitterCensus? census = null, IEnumerable<MistAssembly>? assemblies = null)
    {
        var (supported, selected) = ProgramFacts.Entry(project);
        var entry = supported ? selected : census is not null ? CensusRoots.RefusedEntry(project, census)
            : throw new UnsupportedConstructException("top-level statements or an unresolved entry point");
        if(entry is { IsTopLevelProgram: true })
        {
            entry = MemberBody.Entry(entry, project, analysis.Integer);
        }

        IEnumerable<CompilationUnit> units = census is null ? project.CompilationUnits : CensusRoots.Units(project, assemblies ?? [project]);
        var closings = analysis.Facts.Closings();
        var carriers = units.SelectMany(unit => unit.Extensions).Select(closings.Carriers.Of);
        var closure = new CloseDeclarations(signature => BodyCheck.Lower(bodyRequest(signature)), census,
            (signature, refusals) => refusals.Attempt(() => BodyLowering.Inspect(bodyRequest(signature), refusals)), analysis.Facts.Overrides, closings, analysis.Unit);
        return closure.From(entry, units.SelectMany(unit => unit.Types).Concat(carriers));

        BodyRequest bodyRequest(ClosedSignature signature)
        {
            return analysis.Request(signature.Key.Declaration, signature.Closing, signature.Key.Retained, signature.ForwardTo) with
            {
                Receiver = signature.Key.Owner,
                Writer = signature.Writer,
                Values = closings,
            };
        }
    }
}