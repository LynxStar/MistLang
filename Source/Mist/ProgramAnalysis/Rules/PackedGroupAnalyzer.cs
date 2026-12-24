using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PackedGroupAnalyzer : IProgramAnalyzer
{
    public string Id => "packed-groups";

    public void Analyze(AnalysisContext context)
    {
        foreach(var group in context.Types.OfType<ConcreteType>().SelectMany(type => type.PackedGroups))
        {
            foreach(var (node, text) in PackedLayout.Of(group).Refusals)
            {
                context.Report(ProgramModelDiagnostics.PackedGroup, node, [], new TextValue(text));
            }
        }
    }
}
