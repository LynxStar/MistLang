using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a holder completes the task it holds (ownership-v3 Requirement 19.1): an await where the C# body may await, a
/// blocking completion where it may not.
/// </summary>
internal static class TaskReleases
{
    public static string Completion(string name, IMistType type, bool blocking, bool dropsResult = false)
    {
        var single = TaskResult.IsValueTask(type);
        if((single || dropsResult) && TaskResult.Of(type) is { } result && DropInsertion.Releases(result))
        {
            var taken = BodyEmitter.TemporaryName();
            var completed = blocking ? $"{name}{(single ? ".AsTask()" : "")}.GetAwaiter().GetResult()" : $"(await {name})";
            var release = TaskResult.Awaits(result) ? Completion(taken, result, blocking, dropsResult) : DropInsertion.Release(taken, result, awaits: !blocking);
            return $"if ({completed} is {{ }} {taken}) {{ {release} }}";
        }

        if(TaskResult.IsTask(type))
        {
            return blocking ? $"{Complete(name)};" : $"await {name};";
        }

        if(UnionMembers.Union(TypeNameEmitter.Closed(type)) is { } union && OptionalUnion.InnerType(union) is { } inner)
        {
            var present = BodyEmitter.TemporaryName();
            return $"if ({name} is {{ }} {present}) {{ {Completion(present, inner, blocking, dropsResult)} }}";
        }

        return blocking ? $"{DropInsertion.ScopeExitChain(name, type)};" : $"await {name}.{UnionDropEmitter.AwaitAtScopeExit}();";
    }

    public static string Held(string name, IMistType type, HeldTask held, bool blocking, bool dropsResult = false, bool absentable = false, bool mayHandOn = false)
    {
        (name, absentable) = mayHandOn ? (Kept(name), true) : (name, absentable);
        type = TypeNameEmitter.Closed(type);
        if(held is HeldTask.Unread && (!absentable || !TaskResult.IsTask(type) || TaskResult.IsValueTask(type)))
        {
            return Completion(name, type, blocking, dropsResult);
        }

        var task = BodyEmitter.TemporaryName();
        return held is HeldTask.Unread
            ? $"if ({name} is {{ }} {task}) {{ {Completion(task, type, blocking, dropsResult)} }}"
            : $"if ({Pending(name, type)} is {{ IsCompleted: false }} {task}) {{ {(blocking ? Complete(ended(task)) : $"await {ended(task)}")}; }}";

        string ended(string running)
        {
            return held is HeldTask.Watched ? Unfaulted(running) : running;
        }
    }

    public static string Pending(string name, IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        var inner = OptionalUnion.InnerType(type);
        var absent = inner is null ? "" : "?";
        return TaskResult.IsValueTask(inner ?? type) ? $"{name}{absent}.AsTask()"
            : TaskResult.IsTask(inner ?? type) ? name
            : $"{name}{absent}.{UnionDropEmitter.AwaitAtScopeExit}().AsTask()";
    }

    public static string Owing(string name, IMistType type, HeldTask held)
    {
        if(held is not HeldTask.Watched)
        {
            return Pending(name, type);
        }

        var task = BodyEmitter.TemporaryName();
        return $"{Pending(name, type)} is {{ }} {task} ? {Unfaulted(task)} : null";
    }

    public static string Kept(string name)
    {
        return $"{TaskCombinators.Member("Kept")}({name})";
    }

    private static string Unfaulted(string task)
    {
        return $"{TypeNames.Of("System.Threading.Tasks.Task")}.WhenAny({task})";
    }

    public static string Complete(string task)
    {
        TaskCombinators.Completes();
        return $"{TypeNames.Of("MistTasks")}.Complete({task})";
    }
}