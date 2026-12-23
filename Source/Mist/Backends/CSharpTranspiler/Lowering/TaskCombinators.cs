using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Task.WhenAll and Task.WhenAny, which the CLR spells with a different SHAPE rather than a different
/// name: it hosts them on a non-generic Task whose overloads answer a task and a task of a task, where
/// Mist declares them on the generic Task answering a task of a result array and a task of a result.
/// Emitting the call as written therefore hands back a type the declaration does not promise -- nothing
/// where a Void[] is promised -- so the backend supplies a wrapper of the declared shape.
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

    public static string Replacing()
    {
        used = true;
        return $"{TypeNames.Of("MistTasks")}.Replacing";
    }

    public static bool Combines(Method callee)
    {
        return callee is { Name: "WhenAll" or "WhenAny", ParametersList.Count: 1 }
            && IsTask(callee.DeclaringType);
    }

    public static string Rewrite(Method callee, IReadOnlyList<string> arguments)
    {
        used = true;
        return $"{TypeNames.Of("MistTasks")}.{callee.Name}({arguments[0]})";
    }

    /// <summary>
    /// The CLR call itself, for a result nothing reads: the wrapper exists only to supply the declared
    /// shape, and a value that is discarded never observes one.
    /// </summary>
    public static string Discarded(Method callee, string argument)
    {
        return $"{TypeNames.Of("System.Threading.Tasks.Task")}.{callee.Name}({argument})";
    }

    private static bool IsTask(MemberType? declaring)
    {
        return declaring is not null
            && (declaring.FullyQualifiedName == WellKnownTypes.TaskGeneric.FullyQualifiedName
                || declaring.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName);
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistTasks");

        using(writer.Block())
        {
            writer.WriteLine(
                $"public static async {TypeNames.Of("System.Threading.Tasks.Task")}<{TypeNames.Of("Standard.Void")}[]> WhenAll({TypeNames.Of("System.Threading.Tasks.Task")}[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine($"await {TypeNames.Of("System.Threading.Tasks.Task")}.WhenAll(tasks);");
                writer.WriteLine($"return new {TypeNames.Of("Standard.Void")}[tasks.Length];");
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                $"public static {TypeNames.Of("System.Threading.Tasks.Task")}<T[]> WhenAll<T>({TypeNames.Of("System.Threading.Tasks.Task")}<T>[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine($"return {TypeNames.Of("System.Threading.Tasks.Task")}.WhenAll(tasks);");
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                $"public static {TypeNames.Of("System.Threading.Tasks.Task")} WhenAny({TypeNames.Of("System.Threading.Tasks.Task")}[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine(
                    $"return {TypeNames.Of("System.Threading.Tasks.TaskExtensions")}.Unwrap({TypeNames.Of("System.Threading.Tasks.Task")}.WhenAny(tasks));");
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                $"public static {TypeNames.Of("System.Threading.Tasks.Task")}<T> WhenAny<T>({TypeNames.Of("System.Threading.Tasks.Task")}<T>[] tasks)");
            using(writer.Block())
            {
                writer.WriteLine(
                    $"return {TypeNames.Of("System.Threading.Tasks.TaskExtensions")}.Unwrap({TypeNames.Of("System.Threading.Tasks.Task")}.WhenAny(tasks));");
            }

            var pending = TypeNames.Of("System.Threading.Tasks.Task");
            writer.WriteBlankLine();
            writer.WriteLine($"public static T Replacing<T>(T value, T old, {TypeNames.Of("System.Collections.Generic.List")}<{pending}> replaced, {TypeNames.Of("System.Func")}<T, {pending}> task, bool read)");
            using(writer.Block())
            {
                writer.WriteLine("if (task(old) is { } pending && !(read && pending.IsCompleted))");
                using(writer.Block())
                {
                    writer.WriteLine("lock (replaced)");
                    using(writer.Block())
                    {
                        writer.WriteLine("if (replaced.Count == replaced.Capacity)");
                        using(writer.Block())
                        {
                            writer.WriteLine("_ = replaced.RemoveAll(static task => task.IsCompletedSuccessfully);");
                        }

                        writer.WriteBlankLine();
                        writer.WriteLine("replaced.Add(pending);");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static void Complete({TypeNames.Of("System.Threading.Tasks.Task")} task) => task.GetAwaiter().GetResult();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Complete({TypeNames.Of("System.Threading.Tasks.ValueTask")} task) => task.AsTask().GetAwaiter().GetResult();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Complete<T>({TypeNames.Of("System.Threading.Tasks.ValueTask")}<T> task) => task.AsTask().GetAwaiter().GetResult();");
        }
    }
}