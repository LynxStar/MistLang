using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Reports what <see cref="HandOuts"/> refuses: an Owned_Value handed out where a Shared_Reference is expected, and
/// an ordinary value narrowed to an Owned_Value type.
/// </summary>
internal sealed class HandOutAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var found in HandOuts.Of(context.Nodes, context).Concat(HandOuts.Declared(context)))
        {
            context.Report(found.Descriptor, found.At, found.About, new NameValue(found.Shown), DiagnosticSnapshot.Type(found.From), DiagnosticSnapshot.Type(found.To));
        }
    }
}