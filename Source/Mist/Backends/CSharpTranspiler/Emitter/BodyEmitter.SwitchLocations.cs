using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwitchLocation(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        var live = RetestsLocation(selection);
        var subject = live ? RenderDirectLocation(selection.Scrutinee, diagnostics) : TemporaryName();
        var arms = PackTuplePatterns.Reached(selection.Arms).ToArray();

        for(var i = 0; i < arms.Length; i++)
        {
            var arm = arms[i];
            using var names = LocalNames.RenamePattern(arm.Pattern);
            writer.Append("(");
            if(i == 0 && !live)
            {
                EmitScrutinee(selection.Scrutinee, RelationalPrecedence + 1, writer, diagnostics);
                writer.Append($" is var {subject} && ");
            }

            writer.Append($"{subject} is ");
            EmitArmTest(arm, selection, writer, diagnostics, guardLead: " && ");
            writer.Append(" ? ref ");
            EmitLocation(arm.Result, writer, diagnostics, readOnly);
            writer.Append(" : ref ");
        }

        LifetimeLowering.RequireRuntime();
        writer.Append($"MistOwnership.NoMatchingLocation<{TypeNameEmitter.EmitInferable(selection.Type)}>()");
        writer.Append(new string(')', arms.Length));
    }
}