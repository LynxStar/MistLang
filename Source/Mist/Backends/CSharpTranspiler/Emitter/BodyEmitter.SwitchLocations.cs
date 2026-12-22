using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwitchLocation(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        LifetimeLowering.RequireRuntime();
        EmitLocationSelection(selection, writer, diagnostics, byRef: true,
            arm => EmitLocation(arm.Result, writer, diagnostics, readOnly));
    }

    private static void EmitLocationSelection(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics,
        bool byRef, Action<SwitchArm> emitResult)
    {
        var storage = SwitchPatternStorage(selection, diagnostics);
        var live = storage?.Selection is not null || RetestsLocation(selection, storage)
            || (storage is not null && selection.Arms.Any(arm => BorrowsPatternReceiver(arm.Pattern, selection.Scrutinee.Type)));
        var subject = live ? storage!.Location : TemporaryName();
        var arms = PackTuplePatterns.Reached(selection.Arms).ToArray();
        var (_, _, copyOptional, retainOptional) = SwitchPatternReceiver(selection);

        for(var i = 0; i < arms.Length; i++)
        {
            var arm = arms[i];
            using var names = LocalNames.RenamePattern(arm.Pattern);
            writer.Append("(");
            if(i == 0 && storage?.Selection is { } select)
            {
                writer.Append($"{select} && ");
            }
            else if(i == 0 && !live)
            {
                EmitScrutinee(selection.Scrutinee, RelationalPrecedence + 1, writer, diagnostics, copyOptional: copyOptional, retainOptional: retainOptional);
                writer.Append($" is var {subject} && ");
            }

            writer.Append($"{subject} is ");
            EmitArmTest(arm, selection, storage, writer, diagnostics, guardLead: " && ");
            writer.Append(byRef ? " ? ref " : " ? ");
            emitResult(arm);
            writer.Append(byRef ? " : ref " : " : ");
        }

        writer.Append(byRef
            ? $"{TypeNames.Of("MistOwnership")}.NoMatchingLocation<{TypeNameEmitter.EmitInferable(selection.Type)}>()"
            : $"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}()");
        writer.Append(new string(')', arms.Length));
    }
}