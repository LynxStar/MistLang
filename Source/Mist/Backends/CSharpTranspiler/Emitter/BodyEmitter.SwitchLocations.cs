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

    internal static bool SwitchPreparesScrutinee(SwitchExpression choice)
    {
        var plan = LifetimeLowering.Active;
        return plan.HeldLeaves(choice).Count + plan.LentLeaves(choice).Count > 0;
    }

    private static UnitHoisting.Hoisting? EmitHoistedScrutinee(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        return SwitchPreparesScrutinee(choice) ? null : EmitHoisted(choice.Scrutinee, writer, diagnostics);
    }

    /// <summary>
    /// A selection with held leaves is evaluated here and not ahead of its switch, because the temporaries that
    /// hold the leaves are declared only as the switch begins.
    /// </summary>
    private static UnitHoisting.Hoisting? PrepareHeldSelection(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics, out PatternStorage? storage)
    {
        storage = null;
        if(!SwitchPreparesScrutinee(choice))
        {
            return null;
        }

        if(LeavesOutliveSelection(choice.Scrutinee)
            && choice.Arms.Any(arm => LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Any()))
        {
            storage = new PatternStorage(PrepareSelectedLocation(choice.Scrutinee, writer, diagnostics, choice));
            return null;
        }

        return EmitHoisted(choice.Scrutinee, writer, diagnostics);
    }

    private static bool LeavesOutliveSelection(Expression source)
    {
        return LocationOperand(source) switch
        {
            SwitchExpression choice => (LifetimeLowering.Active.LentLeaves(choice).Count > 0 && LeavesOutliveSelection(choice.Scrutinee)) is var located
                && choice.Arms.All(arm => BindingsOutliveSelection(choice, arm, located) && LeavesOutliveSelection(arm.Result)),
            CoalesceExpression coalesce => LeavesOutliveSelection(coalesce.Left) && LeavesOutliveSelection(coalesce.Right),
            _ => true,
        };
    }

    private static void EmitLocationSelection(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics,
        bool byRef, Action<SwitchArm> emitResult)
    {
        var copied = CopiesScrutinee(selection, native: false);
        var storage = SwitchPatternStorage(selection, diagnostics, copied);
        var copies = TestsCopyOfLocation(selection, storage, copied);
        var live = storage?.Selection is not null || RetestsLocation(selection, storage)
            || (storage is not null && !copies && selection.Arms.Any(arm => BorrowsPatternReceiver(arm.Pattern, selection.Scrutinee.Type)));
        var subject = live ? storage!.Location : TemporaryName();
        storage = copies ? storage! with { Copy = subject } : storage;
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