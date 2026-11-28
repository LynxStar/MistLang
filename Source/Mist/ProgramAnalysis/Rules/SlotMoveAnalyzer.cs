using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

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
                    ProgramAnalysisDiagnostics.MoveOutOfOwningSlot, move.Leaf.Node, [move.Leaf], new EnumValue(move.Action), new NameValue(move.Location),
                    new TextValue(Remedy(move.Leaf.Type, context.Model.Clones)));
            }
        }
    }

    public static string Remedy(IMistType type, CloneDerivation clones)
    {
        var take = TaskResult.IsTask(type) ? "Declare it optional and take its value with ':='"
            : Defaultability.HasDefault(type) ? "Take its value with ':='"
            : OwnedTypes.Unwrapped(type) is TypeParameter ? null
            : "Make it optional and take its value with ':='";
        var clonable = clones.Judge(type).Kind == CloneKind.Declared
            || (clones.Judge(type).Kind == CloneKind.Derived && OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.None);

        return (take, clonable) switch
        {
            (null, true) => "Replace it with '=:', or copy it with 'Clone()'.",
            (null, false) => "Replace it with '=:'.",
            (_, true) => $"{take}, replace it with '=:', or copy it with 'Clone()'.",
            _ => $"{take}, or replace it with '=:'.",
        };
    }
}