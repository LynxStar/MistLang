using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitScoped(Block block, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var plan = LifetimeLowering.Active;

        if(!plan.Bound.TryGetValue(block, out var binding))
        {
            EmitStatements(block.Statements, 0, writer, diagnostics);
            return;
        }

        if(plan.Taken.TryGetValue(binding, out var taken) && LifetimeLowering.FlagOf(taken.Holder) is { } handed)
        {
            writer.WriteLine($"{handed} = false;");
        }

        if(plan.ReleaseOf(binding) is LifetimeRelease.None)
        {
            EmitStatements(block.Statements, 0, writer, diagnostics);
            return;
        }

        var flag = plan.ReleaseOf(binding) is LifetimeRelease.Guarded ? LifetimeLowering.Flag(binding, owned: true, writer) : null;
        EmitWrapped([(flag, CompletedFirst(binding) + Released(LocalNames.Of(binding), binding.Type))], 0, () => EmitStatements(block.Statements, 0, writer, diagnostics), writer);
    }

    /// <summary>
    /// The holder's flag is read after the stored value is made, since making it may have moved the old
    /// value away, and the old value is released after the store, so a release that throws leaves the
    /// holder owning only the new one.
    /// </summary>
    private static bool EmitReplacing(Statement statement, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(statement is not ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: false } assignment })
        {
            return false;
        }

        var (owner, release) = LifetimeLowering.Active.Replaced(assignment) is var (planned, owed) ? (planned, owed)
            : assignment.Target is LocalReferenceExpression { Local: var kept } && LifetimeLowering.IsReleasedAtExit(kept) ? (null, LifetimeRelease.AtExit)
            : TaskReleases.HeldField(assignment.Target) is { } field && !LifetimeLowering.Active.Covers(field) ? (null, LifetimeRelease.AtExit)
            : ((object?)null, LifetimeRelease.None);

        if(release is LifetimeRelease.None)
        {
            return false;
        }

        var target = assignment.Target is LocalReferenceExpression { Local: var local } ? LocalNames.Of(local) : Render(assignment.Target, diagnostics);
        var old = TemporaryName();
        var made = TemporaryName();
        var flag = owner is null ? null : LifetimeLowering.FlagOf(owner);

        writer.WriteLine($"var {old} = {target};");
        EmitSequenced(assignment.Value, $"{TypeNameEmitter.Emit(assignment.Target.Type)} {made} = ", writer, diagnostics, slot: assignment.Target.Type);

        var held = release is LifetimeRelease.Guarded || flag is not null ? TemporaryName() : null;
        if(held is not null)
        {
            writer.WriteLine($"var {held} = {flag ?? "false"};");
        }

        writer.WriteLine($"{target} = {made};");
        if(flag is not null)
        {
            writer.WriteLine($"{flag} = true;");
        }

        EmitGuarded(held, owner is null && TaskReleases.HeldField(assignment.Target) is not null ? ReleasedField(old, assignment.Target.Type) : Released(old, assignment.Target.Type), writer);
        return true;
    }

    private static void EmitReplacingExpression(AssignmentExpression assignment, object owner, LifetimeRelease release, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var old = TemporaryName();
        var owned = LifetimeLowering.Replacing(owner) ?? (release is LifetimeRelease.Guarded ? "false" : "true");

        writer.Append("MistOwnership.Replaced(ref ");
        writer.Append(assignment.Target is LocalReferenceExpression { Local: var local } ? LocalNames.Of(local) : Render(assignment.Target, diagnostics));
        writer.Append(", ");
        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
        var ending = TaskResult.Awaits(assignment.Target.Type)
            ? $"{{ {TaskReleases.Completion(old, assignment.Target.Type, blocking: true)} }}"
            : DropInsertion.ScopeExitChain(old, assignment.Target.Type);
        writer.Append($", {owned}, static {old} => {ending})");
    }
}