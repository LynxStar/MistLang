using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitScoped(Block block, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var plan = LifetimeLowering.Active;

        if(plan.Bound.TryGetValue(block, out var binding) && plan.ReleaseOf(binding) is not LifetimeRelease.None and var owed)
        {
            var flag = owed is LifetimeRelease.Guarded ? LifetimeLowering.Flag(binding, owned: true, writer) : null;
            EmitWrapped([(flag, Released(LocalNames.Of(binding), binding.Type))], 0, () => EmitStatements(block.Statements, 0, writer, diagnostics), writer);
            return;
        }

        if(plan.ReleaseAt(block) is not var (held, release) || !plan.Scrutinees.TryGetValue(block, out var scrutinee)
            || (release is LifetimeRelease.None && LifetimeLowering.FlagOf(held) is null))
        {
            EmitStatements(block.Statements, 0, writer, diagnostics);
            return;
        }

        writer.WriteLine("try");

        using(writer.Block())
        {
            EmitStatements(block.Statements, 0, writer, diagnostics);
        }

        writer.WriteLine("finally");

        using(writer.Block())
        {
            EmitScopeRelease(held, release, scrutinee, writer);
        }
    }

    /// <summary>
    /// The holder's flag is read after the stored value is made, since making it may have moved the old
    /// value away, and the old value is released after the store, so a release that throws leaves the
    /// holder owning only the new one.
    /// </summary>
    private static bool EmitReplacing(Statement statement, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(statement is not ExpressionStatement { Expression: AssignmentExpression assignment }
            || LifetimeLowering.Active.Replaced(assignment) is not var (owner, release))
        {
            return false;
        }

        var target = assignment.Target is LocalReferenceExpression { Local: var local } ? LocalNames.Of(local) : Render(assignment.Target, diagnostics);
        var old = TemporaryName();
        var made = TemporaryName();
        var flag = LifetimeLowering.FlagOf(owner);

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

        EmitGuarded(held, Released(old, assignment.Target.Type), writer);
        return true;
    }
}