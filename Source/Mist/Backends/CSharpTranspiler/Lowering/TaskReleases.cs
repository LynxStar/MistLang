using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a holder completes the task it holds (ownership-v3 Requirement 19.1): an await where the C# body may await, a
/// blocking completion where it may not. An optional completes only a task that is there, and a union completes through
/// its carrier.
/// </summary>
internal static class TaskReleases
{
    public static string Completion(string name, IMistType type, bool blocking)
    {
        if(TaskResult.IsValueTask(type) && TaskResult.Of(type) is { } result && DropInsertion.Releases(result))
        {
            var taken = BodyEmitter.TemporaryName();
            var completed = blocking ? $"{name}.AsTask().GetAwaiter().GetResult()" : $"(await {name})";
            return $"if ({completed} is {{ }} {taken}) {{ {DropInsertion.DropChain(taken, result)}; }}";
        }

        if(TaskResult.IsTask(type))
        {
            return blocking ? $"{Complete(name)};" : $"await {name};";
        }

        if(UnionMembers.Union(TypeNameEmitter.Closed(type)) is { } union && OptionalUnion.InnerType(union) is { } inner)
        {
            var present = BodyEmitter.TemporaryName();
            return $"if ({name} is {{ }} {present}) {{ {Completion(present, inner, blocking)} }}";
        }

        return blocking ? $"{DropInsertion.ScopeExitChain(name, type)};" : $"await {name}.{UnionDropEmitter.AwaitAtScopeExit}();";
    }

    public static string Complete(string task)
    {
        TaskCombinators.Completes();
        return $"{TypeNames.Of("MistTasks")}.Complete({task})";
    }
}