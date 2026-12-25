using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    private static void EmitTaskState(CSharpWriter writer)
    {
        var table = TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable");
        var task = TypeNames.Of("System.Threading.Tasks.Task");
        var valueTask = TypeNames.Of("System.Threading.Tasks.ValueTask");
        var completion = TypeNames.Of("System.Threading.Tasks.TaskCompletionSource");
        writer.WriteLine("private sealed class TaskCall(Call call) { public readonly Call Call = call; }");
        // A completed task can be shared by two calls that returned equal payloads with different construction states.
        writer.WriteLine($"private static readonly {table}<{task}, TaskCall> taskStates = new();");
        writer.WriteLine($"public static {task}<T> Track<T>(Call call, {task}<T> result)");
        using(writer.Block())
        {
            writer.WriteLine("if (taskStates.TryGetValue(result, out _)) { return result; }");
            writer.WriteLine("if (!result.IsCompleted) { _ = taskStates.GetValue(result, _ => new TaskCall(call)); return result; }");
            writer.WriteLine("if (!result.IsCompletedSuccessfully || call.ReturnConstructed.IsFullyConstructed) { return result; }");
            writer.WriteLine($"var completion = new {completion}<T>({TypeNames.Of("System.Threading.Tasks.TaskCreationOptions")}.RunContinuationsAsynchronously);");
            writer.WriteLine("taskStates.Add(completion.Task, new TaskCall(call));");
            writer.WriteLine("completion.SetResult(result.GetAwaiter().GetResult());");
            writer.WriteLine("return completion.Task;");
        }

        writer.WriteBlankLine();
        var function = TypeNames.Of("System.Func");
        writer.WriteLine($"public static {task}<T> Schedule<T>({function}<(T Value, State Constructed)> produce)");
        using(writer.Block())
        {
            writer.WriteLine("var call = Call.Create();");
            writer.WriteLine($"return Track(call, {task}.Run(() => Return(call, produce())));");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static {task}<T> ScheduleAsync<T>({function}<{task}<(T Value, State Constructed)>> produce)");
        using(writer.Block())
        {
            writer.WriteLine("var call = Call.Create();");
            writer.WriteLine($"return Track(call, {task}.Run(async () => Return(call, await produce().ConfigureAwait(false))));");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static {valueTask}<T> Track<T>(Call call, {valueTask}<T> result) => new(Track(call, result.AsTask()));");
        writer.WriteLine($"public static async {valueTask}<(T Value, State Constructed)> Await<T>({task}<T> task)");
        using(writer.Block())
        {
            writer.WriteLine("var value = await task.ConfigureAwait(false);");
            writer.WriteLine("return Result(taskStates.TryGetValue(task, out var state) ? state.Call : default, value);");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static {valueTask}<(T Value, State Constructed)> Await<T>({valueTask}<T> task) => Await(task.AsTask());");
        writer.WriteBlankLine();
    }
}