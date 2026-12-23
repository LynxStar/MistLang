using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<LocalVariable, ReplacedTaskList>? replacedTasks;

    private sealed record ReplacedTaskList(string Name, IReadOnlyDictionary<AssignmentExpression, HeldTask> Owed, IReadOnlySet<ReturnStatement> Returns);

    private static string? DeclareReplacedTasks(
        LocalDeclarationStatement declaration, IReadOnlyList<Statement> later, LifetimeRelease release, CSharpWriter writer)
    {
        return DeclareReplacedTasks(declaration.Local, ReplacedTasks.Owed(declaration, later, release), later, release, writer);
    }

    private static string? DeclareReplacedTasks(
        LocalVariable local, IReadOnlyDictionary<AssignmentExpression, HeldTask> owed, IReadOnlyList<Statement> later, LifetimeRelease release, CSharpWriter writer)
    {
        if(owed.Count == 0)
        {
            return null;
        }

        var name = TemporaryName();
        var returns = later.SelectMany(AsyncCallGraph.OwnNodes).OfType<ReturnStatement>().ToHashSet<ReturnStatement>(ReferenceEqualityComparer.Instance);
        replacedTasks ??= new Dictionary<LocalVariable, ReplacedTaskList>(ReferenceEqualityComparer.Instance);
        replacedTasks[local] = new ReplacedTaskList(name, owed, returns);
        writer.WriteLine($"var {name} = new {TypeNames.Of("System.Collections.Generic.List")}<{TypeNames.Of("System.Threading.Tasks.Task")}>();");
        var blocking = release is LifetimeRelease.None || LifetimeLowering.Active.TaskOf(local) is not null ? !AwaitsReleases : blockingAwaits;
        return blocking
            ? $"{TypeNames.Of("System.Threading.Tasks.Task")}.WhenAll({name}).GetAwaiter().GetResult();"
            : AwaitedOwing(name);
    }

    private static List<(string?, string)> DeclareReplacedTargets(TupleDeconstructionStatement deconstruction, IReadOnlyList<Statement> later, CSharpWriter writer)
    {
        var owing = new List<(string?, string)>();
        foreach(var target in deconstruction.Targets.Where(target => TaskResult.Awaits(target.Type)))
        {
            var release = LifetimeLowering.Active.ReleaseOf(target);
            if(DeclareReplacedTasks(target, ReplacedTasks.Owed(target, deconstruction, later, release, HeldTask.Unread), later, release, writer) is { } replaced)
            {
                owing.Add((null, replaced));
            }
        }

        return owing;
    }

    private static string ReleaseTarget(LocalVariable target, TupleDeconstructionStatement deconstruction, IReadOnlyList<Statement> later)
    {
        return LifetimeLowering.Active.TaskOf(target) is { } held
            ? TaskReleases.Held(LocalSlot(target), target.Type, held, !AwaitsReleases,
                dropsResult: EndedValues.IsUnread(target, TaskHolders.Elements(deconstruction).First(pair => ReferenceEquals(pair.Target, target)).Element, later))
            : ReleasedAtScope(LocalSlot(target), target.Type);
    }

    private static bool EmitTaskReplacement(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(assignment is not { IsCoalescing: false, Target: LocalReferenceExpression { Local: var local } }
            || replacedTasks?.GetValueOrDefault(local) is not { } replaced || !replaced.Owed.TryGetValue(assignment, out var held))
        {
            return false;
        }

        var slot = LocalSlot(local);
        var type = AnonymousReach.Mentions(local.Type) ? "" : $"<{TypeNameEmitter.Emit(local.Type)}>";
        writer.Append($"{slot} = {TaskCombinators.Replacing()}{type}(");
        EmitEntering(assignment.Value, local.Type, writer, diagnostics);
        var old = TemporaryName();
        writer.Append($", {slot}, {replaced.Name}, static {old} => {TaskReleases.Pending(old, local.Type)}, {(held is HeldTask.Unread ? "false" : "true")})");
        return true;
    }

    /// <summary>
    /// A replaced task the method hands back is its caller's to complete (structured-concurrency 7.6).
    /// </summary>
    private static void KeepReturnedTask(ReturnStatement returned, CSharpWriter writer)
    {
        if(returned.Value is not { } value || Operands.Unwrapped(value) is not LocalReferenceExpression { Local: var local }
            || !TaskResult.IsTask(OptionalUnion.InnerType(local.Type) ?? local.Type) || TaskResult.IsValueTask(local.Type))
        {
            return;
        }

        foreach(var replaced in replacedTasks?.Values.Where(list => list.Returns.Contains(returned)) ?? [])
        {
            var kept = TemporaryName();
            var held = TemporaryName();
            writer.WriteLine($"var {kept} = {LocalSlot(local)};");
            writer.WriteLine($"_ = {replaced.Name}.RemoveAll({held} => (object){held} == {kept});");
        }
    }
}