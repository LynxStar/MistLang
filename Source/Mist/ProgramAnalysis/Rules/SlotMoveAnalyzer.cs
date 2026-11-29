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
                    new TextValue(Remedy(move.Leaf.Type, context.Model.Clones, ReadonlyStorage.Of(move.Leaf, context.MemberOf(move.Leaf)))));
            }
        }
    }

    public static string Remedy(IMistType type, CloneDerivation clones, ReadonlyHit? fixedAt = null)
    {
        var union = UnionMembers.Of(type) is not null;
        var clonable = !union && (clones.Judge(type).Kind == CloneKind.Declared
            || (clones.Judge(type).Kind == CloneKind.Derived && OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.None));

        if(fixedAt is not null)
        {
            return clonable ? "It cannot be exchanged where it is read-only, so copy it with 'Clone()'."
                : fixedAt.Field is { } field ? $"It cannot be exchanged where it is read-only: remove 'readonly' from field '{field.Name}' and replace it with '=:'."
                : "It cannot be exchanged where it is read-only, so it cannot leave its location here.";
        }

        var narrowed = $"take its value with ':=' and narrow what you took with 'is owned {TypeDisplay.Mist(type)}'";
        var take = TaskResult.IsTask(type) ? $"Declare it optional, {narrowed}"
            : Defaultability.HasDefault(type) ? "Take its value with ':='"
            : union || OwnedTypes.Unwrapped(type) is TypeParameter ? null
            : $"Make it optional, {narrowed}";

        return (take, clonable) switch
        {
            (null, true) => "Replace it with '=:', or copy it with 'Clone()'.",
            (null, false) => "Replace it with '=:'.",
            (_, true) => $"{take}, replace it with '=:', or copy it with 'Clone()'.",
            _ => $"{take}, or replace it with '=:'.",
        };
    }
}