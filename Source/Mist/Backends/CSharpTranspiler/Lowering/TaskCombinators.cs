using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Task.WhenAll and Task.WhenAny, which the CLR spells with a different SHAPE rather than a different
/// name: it hosts them on a non-generic Task whose overloads answer a task and a task of a task, where
/// Mist declares them on the generic Task answering a task of a result array and a task of a result.
/// Emitting the call as written therefore hands back a type the declaration does not promise -- nothing
/// where a Void[] is promised -- so the backend supplies a wrapper of the declared shape, exactly as it
/// supplies MistArray. The declaration is the contract and this is the backend keeping it; the stdlib
/// has nothing to answer for here.
/// </summary>
internal static class TaskCombinators
{
    [ThreadStatic]
    private static bool used;

    public static void Reset()
    {
        used = false;
    }

    public static bool Used()
    {
        return used;
    }

    public static void Completes()
    {
        used = true;
    }

    public static bool Combines(Method callee)
    {
        return callee is { Name: "WhenAll" or "WhenAny", ParametersList.Count: 1 }
            && IsTask(callee.DeclaringType);
    }

    public static string Rewrite(Method callee, IReadOnlyList<string> arguments)
    {
        used = true;
        return $"MistTasks.{callee.Name}({arguments[0]})";
    }

    /// <summary>
    /// The CLR call itself, for a result nothing reads: the wrapper exists only to supply the declared
    /// shape, and a value that is discarded never observes one.
    /// </summary>
    public static string Discarded(Method callee, string argument)
    {
        return $"System.Threading.Tasks.Task.{callee.Name}({argument})";
    }

    private static bool IsTask(MemberType? declaring)
    {
        return declaring is not null
            && (declaring.FullyQualifiedName == WellKnownTypes.TaskGeneric.FullyQualifiedName
                || declaring.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName);
    }

    private static void EmitSettles(CSharpWriter writer)
    {
        string[] settled =
        [
            "public static System.Threading.Tasks.Task Settle(System.Threading.Tasks.Task task) { task.GetAwaiter().GetResult(); return task; }",
            "public static System.Threading.Tasks.Task<T> Settle<T>(System.Threading.Tasks.Task<T> task) { task.GetAwaiter().GetResult(); return task; }",
            "public static System.Threading.Tasks.ValueTask Settle(System.Threading.Tasks.ValueTask task) { task.AsTask().GetAwaiter().GetResult(); return default; }",
            "public static System.Threading.Tasks.ValueTask<T> Settle<T>(System.Threading.Tasks.ValueTask<T> task) => new(task.AsTask().GetAwaiter().GetResult());",
            "public static async System.Threading.Tasks.Task<System.Threading.Tasks.Task> SettleAsync(System.Threading.Tasks.Task task) { await task; return task; }",
            "public static async System.Threading.Tasks.Task<System.Threading.Tasks.Task<T>> SettleAsync<T>(System.Threading.Tasks.Task<T> task) { await task; return task; }",
            "public static async System.Threading.Tasks.Task<System.Threading.Tasks.ValueTask> SettleAsync(System.Threading.Tasks.ValueTask task) { await task; return default; }",
            "public static async System.Threading.Tasks.Task<System.Threading.Tasks.ValueTask<T>> SettleAsync<T>(System.Threading.Tasks.ValueTask<T> task) => new(await task);",
        ];

        foreach(var line in settled)
        {
            writer.WriteBlankLine();
            writer.WriteLine(line);
        }
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal static class MistTasks");

        using(writer.Block())
        {
            writer.WriteLine(
                "public static async System.Threading.Tasks.Task<Standard.Void[]> WhenAll(System.Threading.Tasks.Task[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine("await System.Threading.Tasks.Task.WhenAll(tasks);");
                writer.WriteLine("return new Standard.Void[tasks.Length];");
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                "public static System.Threading.Tasks.Task<T[]> WhenAll<T>(System.Threading.Tasks.Task<T>[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine("return System.Threading.Tasks.Task.WhenAll(tasks);");
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                "public static System.Threading.Tasks.Task WhenAny(System.Threading.Tasks.Task[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine(
                    "return System.Threading.Tasks.TaskExtensions.Unwrap(System.Threading.Tasks.Task.WhenAny(tasks));");
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                "public static System.Threading.Tasks.Task<T> WhenAny<T>(System.Threading.Tasks.Task<T>[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine(
                    "return System.Threading.Tasks.TaskExtensions.Unwrap(System.Threading.Tasks.Task.WhenAny(tasks));");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static void Complete(System.Threading.Tasks.Task task) => task.GetAwaiter().GetResult();");
            writer.WriteBlankLine();
            writer.WriteLine("public static void Complete(System.Threading.Tasks.ValueTask task) => task.AsTask().GetAwaiter().GetResult();");
            writer.WriteBlankLine();
            writer.WriteLine("public static void Complete<T>(System.Threading.Tasks.ValueTask<T> task) => task.AsTask().GetAwaiter().GetResult();");
            EmitSettles(writer);
        }
    }
}