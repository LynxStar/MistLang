using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    private static void EmitDelegateState(CSharpWriter writer)
    {
        var callable = TypeNames.Of("System.Delegate");
        var table = TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable");
        writer.WriteLine("private sealed record DelegateState(Flag? Receiver);");
        writer.WriteLine($"private static readonly {table}<{callable}, DelegateState> delegates = new();");
        // The delegate consumes this at entry, before its body can reenter Mist or suspend.
        writer.WriteLine($"[{TypeNames.Of("System.ThreadStatic")}] private static Call delegateCall;");
        writer.WriteLine($"public static T Remember<T>(T target) where T : {callable}");
        using(writer.Block())
        {
            writer.WriteLine("_ = delegates.GetValue(target, static _ => new DelegateState(null));");
            writer.WriteLine("return target;");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static T Remember<T>(T target, State receiver) where T : {callable}");
        using(writer.Block())
        {
            writer.WriteLine("delegates.Add(target, new DelegateState(new Flag(receiver.Copy())));");
            writer.WriteLine("return target;");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static T RememberConstrained<T, TReceiver>(T target, State receiver) where T : {callable}");
        using(writer.Block())
        {
            writer.WriteLine("return typeof(TReceiver).IsValueType ? Remember(target, receiver) : Remember(target);");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"private static Call DelegateCall(Call call, {callable}? target)");
        using(writer.Block())
        {
            writer.WriteLine("if (target is null || !delegates.TryGetValue(target, out var state)) { return default; }");
            writer.WriteLine("return state.Receiver is { } receiver ? call.WithReceiver(State.Alias(receiver)) : call.WithBoxedReceiver(target.Target);");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static Call Receive()");
        using(writer.Block())
        {
            writer.WriteLine("var call = delegateCall;");
            writer.WriteLine("delegateCall = default;");
            writer.WriteLine("return call;");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public readonly struct DispatchScope : {TypeNames.Of("System.IDisposable")}");
        using(writer.Block())
        {
            writer.WriteLine("private readonly Call previous;");
            writer.WriteLine("public DispatchScope(Call call) { previous = delegateCall; delegateCall = call; }");
            writer.WriteLine("public void Dispose() => delegateCall = previous;");
        }

        writer.WriteBlankLine();
        EmitConstrainedReceiverCapture(writer);
        foreach(var returns in new[] { true, false })
        {
            var result = returns ? "TResult" : "void";
            var extra = returns ? ", TResult" : "";
            var invoke = TypeNames.Of(returns ? "System.Func" : "System.Action");
            writer.WriteLine($"public static {result} Dispatch<T, TArgs{extra}>(Call call, T target, TArgs args, {invoke}<T, TArgs{extra}> invoke)");
            using(writer.Block())
            {
                writer.WriteLine("using var scope = new DispatchScope(target?.GetType().Assembly == typeof(MistConstruction).Assembly ? call.WithBoxedReceiver(target) : default);");
                writer.WriteLine($"{(returns ? "return " : "")}invoke(target, args);");
            }

            writer.WriteBlankLine();
        }

        writer.WriteLine($"public static TResult Invoke<T, TArgs, TResult>(Call call, T target, TArgs args, {TypeNames.Of("System.Func")}<T, TArgs, TResult> invoke) where T : {callable}");
        using(writer.Block())
        {
            writer.WriteLine("var previous = delegateCall;");
            writer.WriteLine("delegateCall = DelegateCall(call, target);");
            writer.WriteLine("try { return invoke(target!, args); }");
            writer.WriteLine("finally { delegateCall = previous; }");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static void Invoke<T, TArgs>(Call call, T target, TArgs args, {TypeNames.Of("System.Action")}<T, TArgs> invoke) where T : {callable}");
        using(writer.Block())
        {
            writer.WriteLine("var previous = delegateCall;");
            writer.WriteLine("delegateCall = DelegateCall(call, target);");
            writer.WriteLine("try { invoke(target!, args); }");
            writer.WriteLine("finally { delegateCall = previous; }");
        }

        writer.WriteBlankLine();
    }

    private static void EmitConstrainedReceiverCapture(CSharpWriter writer)
    {
        writer.WriteLine("public static ref T Constrained<T>(ref T receiver, out T captured, out State state)");
        using(writer.Block())
        {
            writer.WriteLine("captured = typeof(T).IsValueType ? default! : receiver;");
            writer.WriteLine("state = true;");
            writer.WriteLine("return ref receiver;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static ref T Constrained<T>(Location<T> receiver, out T captured, out State state)");
        using(writer.Block())
        {
            writer.WriteLine("captured = typeof(T).IsValueType ? default! : receiver.Value;");
            writer.WriteLine("state = State.Share(ref receiver.Constructed);");
            writer.WriteLine("return ref receiver.Value;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static T CaptureReference<T>(T receiver) => typeof(T).IsValueType ? default! : receiver;");
        writer.WriteBlankLine();
    }
}