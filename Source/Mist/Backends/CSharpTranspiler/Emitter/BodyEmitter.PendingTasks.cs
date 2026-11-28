using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The emission <see cref="PendingTasks"/> decides: a settled producer is completed where it stands and yields its finished
/// task, and a relevant task still lent a value is completed before that value's release. A lambda's held parameter is
/// released at the lambda's exit, as a method's is: a delegate call hands it over.
/// </summary>
internal static partial class BodyEmitter
{
    private static void EmitSettled(Expression producer, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        TaskCombinators.Completes();
        writer.Append(blockingAwaits ? "MistTasks.Settle(" : "(await MistTasks.SettleAsync(");
        EmitMarked(producer, writer, diagnostics);
        writer.Append(blockingAwaits ? ")" : "))");
    }

    private static List<(string? Flag, string Release)> HeldParameters(IReadOnlyList<(LocalVariable Parameter, LifetimeRelease Release)> owned, CSharpWriter writer)
    {
        var flags = owned.Select(released => released.Release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(released.Parameter, owned: true, writer) : null).ToList();
        return [.. owned.Select((released, i) => (flags[i], CompletedFirst(released.Parameter) + Released(LocalNames.Of(released.Parameter), released.Parameter.Type)))];
    }

    private static string CompletedFirst(object lender)
    {
        return string.Concat(PendingTasks.HoldersOf(lender).Select(Completed));
    }

    private static string Completed(LocalVariable holder)
    {
        var completion = TaskReleases.Completion(LocalNames.Of(holder), holder.Type, blockingAwaits);

        return (LifetimeLowering.FlagOf(holder) ?? (holder.Parameter is { } parameter ? LifetimeLowering.FlagOf(parameter) : null)) switch
        {
            { } flag => $"if ({flag}) {{ {completion} }} ",
            null when PendingTasks.IsAssigned(holder) => completion + " ",
            null => "",
        };
    }
}