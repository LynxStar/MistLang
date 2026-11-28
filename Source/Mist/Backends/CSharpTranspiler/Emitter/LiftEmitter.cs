using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A lift is a task C# has to build around a value: <c>Task.Run</c> over the operand. Where <see cref="LiftOperands"/>
/// evaluates the call's operands at the lift, a delegate taking them is invoked there with each in order, and the task calls
/// with what it was given, so the task never reads a variable that changed after the lift.
/// </summary>
internal static class LiftEmitter
{
    public static void Emit(AsyncExpression lift, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var run = AsyncLifts.NeedsAwait(lift.Operand) ? "System.Threading.Tasks.Task.Run(async () => " : "System.Threading.Tasks.Task.Run(() => ";
        var evaluated = LiftOperands.Of(lift, new ThisTiers()) ?? [];

        if(evaluated.Count == 0)
        {
            writer.Append(run);
            BodyEmitter.EmitInTask(lift.Operand, [], writer, diagnostics);
            writer.Append(")");
            return;
        }

        var names = evaluated.Select(_ => BodyEmitter.TemporaryName()).ToList();
        var types = string.Join(", ", evaluated.Select(operand => TypeNameEmitter.Emit(operand.Type)).Append(TypeNameEmitter.Emit(lift.Type)));
        writer.Append($"((System.Func<{types}>)(({string.Join(", ", names)}) => {run}");
        BodyEmitter.EmitInTask(lift.Operand, [.. evaluated.Zip(names)], writer, diagnostics);
        writer.Append(")))(");

        for(var i = 0; i < evaluated.Count; i++)
        {
            writer.Append(i == 0 ? "" : ", ");
            BodyEmitter.EmitExpression(evaluated[i], writer, diagnostics);
        }

        writer.Append(")");
    }
}