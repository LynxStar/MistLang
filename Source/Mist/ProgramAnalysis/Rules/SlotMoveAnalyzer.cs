using Mist.Common.Diagnostics;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class SlotMoveAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            foreach(var move in SlotMoves.For(root.Root, context))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.MoveOutOfOwningSlot, move.Leaf.Node, [move.Leaf], new EnumValue(move.Action), new NameValue(move.Location));
            }
        }
    }
}