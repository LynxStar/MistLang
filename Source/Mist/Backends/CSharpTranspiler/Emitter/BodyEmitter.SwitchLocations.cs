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

    private static PatternStorage? HeldSelectionStorage(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var plan = LifetimeLowering.Active;
        return plan.HeldLeaves(choice).Count > 0 && LeavesOutliveSelection(choice.Scrutinee)
            && choice.Arms.Any(arm => LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Any())
                ? new PatternStorage(PrepareSelectedLocation(choice.Scrutinee, writer, diagnostics))
                : null;
    }

    private static bool LeavesOutliveSelection(Expression source)
    {
        return LocationOperand(source) switch
        {
            SwitchExpression choice => choice.Arms.All(arm => BindingsOutliveSelection(choice, arm) && LeavesOutliveSelection(arm.Result)),
            CoalesceExpression coalesce => LeavesOutliveSelection(coalesce.Left) && LeavesOutliveSelection(coalesce.Right),
            _ => true,
        };
    }

    private static void EmitLocationSelection(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics,
        bool byRef, Action<SwitchArm> emitResult)
    {
        var storage = SwitchPatternStorage(selection, diagnostics);
        var live = storage?.Selection is not null || RetestsLocation(selection, storage)
            || (storage is not null && selection.Arms.Any(arm => BorrowsPatternReceiver(arm.Pattern)));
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