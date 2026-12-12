using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwitchLocation(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        var subject = TemporaryName();
        var narrowed = NarrowedUnion(selection);
        var arms = PackTuplePatterns.Reached(selection.Arms).ToArray();
        var (_, _, copyOptional, retainOptional) = SwitchPatternReceiver(selection);

        for(var i = 0; i < arms.Length; i++)
        {
            var arm = arms[i];
            using var names = LocalNames.RenamePattern(arm.Pattern);
            writer.Append("(");
            if(i == 0)
            {
                EmitScrutinee(selection.Scrutinee, RelationalPrecedence + 1, writer, diagnostics, copyOptional: copyOptional, retainOptional: retainOptional);
                writer.Append($" is var {subject} && ");
            }

            writer.Append($"{subject} is ");
            EmitArmHead(arm, selection.Scrutinee.Type, narrowed, writer, diagnostics,
                guardLead: " && ", copyBindings: copyOptional, retainOptional: retainOptional);
            writer.Append(" ? ref ");
            EmitLocation(arm.Result, writer, diagnostics, readOnly);
            writer.Append(" : ref ");
        }

        LifetimeLowering.RequireRuntime();
        writer.Append($"MistOwnership.NoMatchingLocation<{TypeNameEmitter.EmitInferable(selection.Type)}>()");
        writer.Append(new string(')', arms.Length));
    }
}