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

    public static string Member(string name)
    {
        used = true;
        return $"{TypeNames.Of("MistTasks")}.{name}";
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
            var flag = $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}<bool>";
            writer.WriteBlankLine();
            writer.WriteLine($"private static readonly {TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<{pending}, {flag}> handed = new();");
            foreach(var (name, body) in new[]
            {
                ("Returned", $"if (task is {pending} given) {{ _ = handed.TryAdd(given, new {flag}(false)); }}"),
                ("Stored", $"if (task is {pending} given) {{ handed.AddOrUpdate(given, new {flag}(true)); }}"),
                ("Passed", $"if (task is {pending} given && handed.TryGetValue(given, out var stored) && !stored.Value) {{ _ = handed.Remove(given); }}"),
                ("Kept", $"if (task is {pending} given && !handed.TryAdd(given, new {flag}(false))) {{ return default!; }}"),
            })
            {
                writer.WriteBlankLine();
                writer.WriteLine($"public static T {name}<T>(T task)");
                using(writer.Block())
                {
                    writer.WriteLine(body);
                    writer.WriteLine("return task;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static T Replacing<T>(T value, T old, {TypeNames.Of("System.Collections.Generic.List")}<{pending}> replaced, {TypeNames.Of("System.Func")}<T, {pending}> task, bool read, object? incoming = null)");
            using(writer.Block())
            {
                writer.WriteLine("if (!ReferenceEquals(old, incoming) && task(old) is { } pending && !(read && pending.IsCompleted))");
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

            var lending = $"{TypeNames.Of("System.Collections.Generic.List")}<{pending}> lent, {TypeNames.Of("System.Func")}<T, {pending}> task, object? incoming = null";
            var cell = $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}<T>";
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Lend<T>(T held, {lending})");
            using(writer.Block())
            {
                writer.WriteLine("if (!ReferenceEquals(held, incoming) && task(held) is { IsCompleted: false } pending)");
                using(writer.Block())
                {
                    writer.WriteLine("lock (lent)");
                    using(writer.Block())
                    {
                        writer.WriteLine("_ = lent.RemoveAll(static task => task.IsCompleted);");
                        writer.WriteLine("lent.Add(pending);");
                    }
                }
            }

            foreach(var (returned, taken, read, result) in new[] { ("ref T", "ref T slot", "slot", "ref slot"), (cell, $"{cell} slot", "slot.Value!", "slot"), ("TValue", "TValue value, T held", "held", "value") })
            {
                writer.WriteBlankLine();
                writer.WriteLine($"public static {returned} {(returned == "TValue" ? "Lending<TValue, T>" : "Lent<T>")}({taken}, {lending})");
                using(writer.Block())
                {
                    writer.WriteLine($"Lend({read}, lent, task, incoming);");
                    writer.WriteLine($"return {result};");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {pending} Running({TypeNames.Of("System.Collections.Generic.List")}<{pending}> lent) => {pending}.WhenAll(lent.FindAll(static task => !task.IsCompleted));");
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Complete({TypeNames.Of("System.Threading.Tasks.Task")} task) => task.GetAwaiter().GetResult();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Complete({TypeNames.Of("System.Threading.Tasks.ValueTask")} task) => task.AsTask().GetAwaiter().GetResult();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static void Complete<T>({TypeNames.Of("System.Threading.Tasks.ValueTask")}<T> task) => task.AsTask().GetAwaiter().GetResult();");
        }
    }
}