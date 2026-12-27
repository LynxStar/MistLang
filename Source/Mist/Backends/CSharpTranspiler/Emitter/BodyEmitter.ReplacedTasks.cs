using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<object, ReplacedTaskList>? replacedTasks;

    private sealed record ReplacedTaskList(
        IReadOnlyDictionary<Expression, HeldTask> Owed, IReadOnlySet<ReturnStatement> Returns, string? Replaced, string? Lent, string? Incoming, bool MayHandOn);

    private static List<(string?, string)> DeclareReplacedTasks(
        LocalDeclarationStatement declaration, IReadOnlyList<Statement> later, LifetimeRelease release, CSharpWriter writer)
    {
        return DeclareReplacedTasks(declaration.Local, declaration.Local.Type, LocalSlot(declaration.Local), ReplacedTasks.Owed(EmissionFlow.Graphs, declaration, later, release), later, release, writer);
    }

    private static List<(string?, string)> DeclareReplacedTasks(
        object holder, IMistType type, string slot, IReadOnlyDictionary<Expression, HeldTask> owed, IReadOnlyList<Statement> later, LifetimeRelease release, CSharpWriter writer)
    {
        var owesLast = ReplacedTasks.OwesLast(holder, type, later, release);
        var mayHandOn = LifetimeLowering.Active.MayHandOn(holder);
        var lends = owesLast || owed.Keys.Any(displacing => displacing is not AssignmentExpression);
        if(owed.Count == 0 && !lends)
        {
            return [];
        }

        var replaced = owed.Keys.Any(displacing => displacing is AssignmentExpression) ? declareList() : null;
        var lent = lends ? declareList() : null;
        var incoming = holder is Parameter ? TemporaryName() : null;
        if(incoming is not null)
        {
            writer.WriteLine($"var {incoming} = {slot};");
        }

        var returns = later.SelectMany(AsyncCallGraph.OwnNodes).OfType<ReturnStatement>().ToHashSet<ReturnStatement>(ReferenceEqualityComparer.Instance);
        replacedTasks ??= new Dictionary<object, ReplacedTaskList>(ReferenceEqualityComparer.Instance);
        replacedTasks[holder] = new ReplacedTaskList(owed, returns, replaced, lent, incoming, mayHandOn);
        var blocking = release is LifetimeRelease.None || LifetimeLowering.Active.TaskOf(holder) is not null ? !AwaitsReleases : blockingAwaits;
        var owing = new List<(string?, string)>();
        if(replaced is not null)
        {
            owing.Add((null, blocking
                ? $"{TypeNames.Of("System.Threading.Tasks.Task")}.WhenAll({replaced}).GetAwaiter().GetResult();"
                : AwaitedOwing(replaced)));
        }

        if(lent is not null)
        {
            var last = owesLast ? $"{TaskCombinators.Member("Lend")}({slot}, {LentTo(lent, type, incoming, owed.Values.Append(LifetimeLowering.Active.TaskOf(holder) ?? HeldTask.Nothing).Contains(HeldTask.Watched) ? HeldTask.Watched : HeldTask.Read, mayHandOn)}); " : "";
            var running = $"{TaskCombinators.Member("Running")}({lent})";
            owing.Add((null, last + (blocking ? $"{running}.GetAwaiter().GetResult();" : $"await {running};")));
        }

        return owing;

        string declareList()
        {
            var name = TemporaryName();
            writer.WriteLine($"var {name} = new {TypeNames.Of("System.Collections.Generic.List")}<{TypeNames.Of("System.Threading.Tasks.Task")}>();");
            return name;
        }
    }

    private static List<(string?, string)> DeclareReplacedTargets(TupleDeconstructionStatement deconstruction, IReadOnlyList<Statement> later, CSharpWriter writer)
    {
        var owing = new List<(string?, string)>();
        foreach(var target in deconstruction.Targets.Where(target => TaskResult.Awaits(target.Type)))
        {
            var release = LifetimeLowering.Active.ReleaseOf(target);
            var owed = ReplacedTasks.Owed(EmissionFlow.Graphs, target, [deconstruction, .. later], release, HeldTask.Unread);
            owing.AddRange(DeclareReplacedTasks(target, target.Type, LocalSlot(target), owed, later, release, writer));
        }

        return owing;
    }

    private static List<(string?, string)> DeclareReplacedParameters(Method method, Block body, CSharpWriter writer)
    {
        var owing = new List<(string?, string)>();
        foreach(var parameter in method.ParametersList.Where(parameter => TaskResult.Awaits(parameter.Type)))
        {
            if(BodyWalker.DescendantsAndSelf(body).OfType<LocalReferenceExpression>().FirstOrDefault(named => TaskHolders.Names(named, parameter)) is not { Local: var local })
            {
                continue;
            }

            var release = LifetimeLowering.Active.ReleaseOf(parameter);
            owing.AddRange(DeclareReplacedTasks(parameter, parameter.Type, LocalSlot(local), ReplacedTasks.Owed(EmissionFlow.Graphs, parameter, body), body.Statements, release, writer));
        }

        return owing;
    }

    private static ReplacedTaskList? ReplacedTasksOf(LocalVariable local)
    {
        return replacedTasks?.GetValueOrDefault(local) ?? (local.Parameter is { } parameter ? replacedTasks?.GetValueOrDefault(parameter) : null);
    }

    private static string LentTo(string list, IMistType type, string? incoming, HeldTask held, bool mayHandOn)
    {
        var old = TemporaryName();
        return $"{list}, static {old} => {TaskReleases.Owing(mayHandOn ? TaskReleases.Kept(old) : old, type, held)}{(incoming is null ? "" : $", {incoming}")}";
    }

    /// <summary>
    /// Records the task a holder has when a call may put another in it (structured-concurrency 7.2). C# keeps no location
    /// across an await, so a later argument that awaits records it instead.
    /// </summary>
    private static string OpenLentTasks(
        IReadOnlyList<Expression> arguments, int index, Parameter? parameter, IMistType? target, Method? callee, string keyword, CSharpWriter writer)
    {
        if(replacedTasks is not { Count: > 0 })
        {
            return "";
        }

        var last = arguments.Count - 1;
        while(last > index && !ContainsAwait(arguments[last]))
        {
            last--;
        }

        if(lentAt(arguments[index]) is var (lent, local))
        {
            var cell = parameter is not null && AsyncLentLocations.TakesCell(callee, parameter);
            if(last > index && !cell)
            {
                return "";
            }

            writer.Append($"{TaskCombinators.Member("Lent")}({keyword}");
            return $", {LentTo(lent.Lent!, local.Type, lent.Incoming, lent.Owed[arguments[index]], lent.MayHandOn)})";
        }

        if(last != index || keyword.Length > 0 || (parameter is not null && AsyncLentLocations.TakesCell(callee, parameter)) || !ContainsAwait(arguments[index]))
        {
            return "";
        }

        var closing = "";
        for(var i = 0; i < index; i++)
        {
            var slot = callee?.ParametersList.ElementAtOrDefault(i);
            if(lentAt(arguments[i]) is var (earlier, held) && (slot is null || !AsyncLentLocations.TakesCell(callee, slot)))
            {
                var type = HandoffType(arguments[index], target, parameter, callee);
                var types = type is null or "var" || AnonymousReach.Mentions(held.Type) ? "" : $"<{type}, {TypeNameEmitter.Emit(held.Type)}>";
                writer.Append($"{TaskCombinators.Member("Lending")}{types}(");
                closing += $", {LocalSlot(held)}, {LentTo(earlier.Lent!, held.Type, earlier.Incoming, earlier.Owed[arguments[i]], earlier.MayHandOn)})";
            }
        }

        return closing;

        static (ReplacedTaskList, LocalVariable)? lentAt(Expression argument)
        {
            return argument is LocalReferenceExpression { Local: var local } && ReplacedTasksOf(local) is { Lent: not null } list && list.Owed.ContainsKey(argument)
                ? (list, local) : null;
        }
    }

    private static string ReleaseTarget(LocalVariable target, TupleDeconstructionStatement deconstruction, IReadOnlyList<Statement> later)
    {
        return LifetimeLowering.Active.TaskOf(target) is { } held
            ? TaskReleases.Held(LocalSlot(target), target.Type, held, !AwaitsReleases,
                dropsResult: EndedValues.IsUnread(EmissionFlow.Graphs, target, TaskHolders.Elements(deconstruction).First(pair => ReferenceEquals(pair.Target, target)).Element, later),
                mayHandOn: LifetimeLowering.Active.MayHandOn(target))
            : ReleasedAtScope(LocalSlot(target), target.Type);
    }

    private static bool EmitTaskReplacement(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(assignment is not { IsCoalescing: false, Target: LocalReferenceExpression { Local: var local } }
            || ReplacedTasksOf(local) is not { } replaced || !replaced.Owed.TryGetValue(assignment, out var held))
        {
            return false;
        }

        var slot = LocalSlot(local);
        var type = AnonymousReach.Mentions(local.Type) ? "" : $"<{TypeNameEmitter.Emit(local.Type)}>";
        writer.Append($"{slot} = {TaskCombinators.Member("Replacing")}{type}(");
        EmitEntering(assignment.Value, local.Type, writer, diagnostics);
        var old = TemporaryName();
        var incoming = replaced.Incoming is { } passed ? $", {passed}" : "";
        writer.Append($", {slot}, {replaced.Replaced}, static {old} => {TaskReleases.Owing(replaced.MayHandOn ? TaskReleases.Kept(old) : old, local.Type, held)}, {(held is HeldTask.Unread ? "false" : "true")}{incoming})");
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
            foreach(var list in new[] { replaced.Replaced, replaced.Lent }.OfType<string>())
            {
                writer.WriteLine($"_ = {list}.RemoveAll({held} => (object){held} == {kept});");
            }
        }
    }
}