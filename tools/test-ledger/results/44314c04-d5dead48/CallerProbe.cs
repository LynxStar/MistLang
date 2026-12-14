using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

internal static class MistCallerProbe
{
    private sealed record Identity(long Value);
    private static readonly ConditionalWeakTable<object, Identity> Identities = new();
    private static readonly object Gate = new();
    private static long identity;
    private static long sequence;

    private static long Id(object? value)
    {
        return value is null ? 0 : Identities.GetValue(value, _ => new Identity(Interlocked.Increment(ref identity))).Value;
    }

    private static void Write(object value)
    {
        var directory = Environment.GetEnvironmentVariable("MIST_CALLER_PROBE");
        if(directory is null)
        {
            return;
        }

        lock(Gate)
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".jsonl"), JsonSerializer.Serialize(value) + "\n");
        }
    }

    internal static long Begin(string statements, string extraTypes, object? ambient)
    {
        var call = Interlocked.Increment(ref sequence);
        var frames = new StackTrace(true).GetFrames().Where(frame => frame.GetMethod()?.DeclaringType?.Assembly == typeof(MistCallerProbe).Assembly)
            .Select(frame => new
            {
                type = frame.GetMethod()?.DeclaringType?.FullName,
                method = frame.GetMethod()?.Name,
                path = frame.GetFileName() is { } path ? Path.GetRelativePath(Environment.GetEnvironmentVariable("MIST_CALLER_REPO")!, path) : null,
                line = frame.GetFileLineNumber(),
                attributes = frame.GetMethod()!.CustomAttributes.Select(attribute => new
                {
                    type = attribute.AttributeType.FullName,
                    arguments = attribute.ConstructorArguments.Select(argument => argument.ToString()).ToArray(),
                }).ToArray(),
            }).ToArray();
        Write(new { kind = "begin", call, thread = Environment.CurrentManagedThreadId, statements, extraTypes,
            ambientType = ambient?.GetType().FullName, ambientId = Id(ambient), frames });
        return call;
    }

    internal static void Units(long call, IEnumerable<object?> asts)
    {
        Write(new { kind = "units", call, astIds = asts.Select(Id).ToArray() });
    }

    internal static void End(long call, Mist.ProgramModel.Model.ProgramModel model, object provider,
        IEnumerable<Mist.Common.Diagnostics.Diagnostic> diagnostics)
    {
        Write(new { kind = "end", call, modelId = Id(model), providerId = Id(provider),
            standardAssemblyId = Id(model.StandardAssembly), internerId = Id(model.TypeInterner),
            typeCount = model.TypesByFQN.Count,
            standardTypes = model.TypesByFQN.Where(pair => pair.Key.StartsWith("Standard.", StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new { name = pair.Key, id = Id(pair.Value) }).ToArray(),
            diagnostics = diagnostics.Select(diagnostic => new { number = diagnostic.Number.Value, severity = diagnostic.Severity.ToString(), diagnostic.Message }).ToArray() });
    }
}
