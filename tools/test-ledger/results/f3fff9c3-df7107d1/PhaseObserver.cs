using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Driver;

namespace Mist.MetadataAudit;

internal static class PhaseObserver
{
    private static readonly string? Destination = Environment.GetEnvironmentVariable("MIST_METADATA_AUDIT");
    private static readonly ConcurrentQueue<object> Events = new();
    private static readonly ConditionalWeakTable<object, Identity> Identities = new();
    private static int nextIdentity;
    private static int sequence;
    [ThreadStatic] private static Stack<int>? parents;

    private static readonly object WriteGate = new();
    private static readonly JsonSerializerOptions Options = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    static PhaseObserver()
    {
        if(Destination is not null)
        {
            Directory.CreateDirectory(Destination);
        }
    }

    private sealed record Identity(int Value);

    internal static int Id(object? value)
    {
        return value is null ? 0 : Identities.GetValue(value, _ => new Identity(Interlocked.Increment(ref nextIdentity))).Value;
    }

    internal static object FileInput(string path)
    {
        return new { path, bytes = File.Exists(path) ? new FileInfo(path).Length : -1,
            sha256 = File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : null };
    }

    internal static object AssemblyInput(LoadedAssemblyInfo info)
    {
        return new { file = FileInput(info.FilePath), assembly = info.MetadataAssembly.FullName,
            mvid = info.MetadataAssembly.ManifestModule.ModuleVersionId, identity = Id(info.MetadataAssembly),
            exported = info.MetadataAssembly.GetExportedTypes().Select(TypeInput).ToArray() };
    }

    internal static object TypeInput(Type type)
    {
        try
        {
            return new { name = type.FullName, assembly = type.Assembly.FullName, mvid = type.Module.ModuleVersionId, token = type.MetadataToken, attributes = type.Attributes.ToString(),
                nested = type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(t => t.IsNestedPublic || t.IsNestedFamily || t.IsNestedFamORAssem).Select(TypeInput).ToArray(),
                members = type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Select(member => new { member.Name, kind = member.MemberType.ToString(), token = member.MetadataToken, signature = member.ToString() }).ToArray() };
        }
        catch(Exception exception)
        {
            return new { name = type.FullName, error = exception.GetType().Name, exception.Message };
        }
    }

    internal static int Record(string phase, object? input = null)
    {
        if(Destination is null)
        {
            return 0;
        }

        var callers = new StackTrace(1, true).GetFrames().Select(frame => new
        {
            method = frame.GetMethod()?.DeclaringType?.FullName + "." + frame.GetMethod()?.Name,
            file = frame.GetFileName(), line = frame.GetFileLineNumber(),
        }).ToArray();
        var ordinal = Interlocked.Increment(ref sequence);
        var observation = new { ordinal, phase, thread = Environment.CurrentManagedThreadId,
            parent = parents is { Count: > 0 } ? parents.Peek() : 0, input, callers };
        lock(WriteGate)
        {
            Events.Enqueue(observation);
            File.AppendAllText(Path.Combine(Destination, $"{Environment.ProcessId}.jsonl"), JsonSerializer.Serialize(observation, Options) + "\n");
        }
        return ordinal;
    }

    internal static IDisposable Begin(string phase, object? input = null)
    {
        var id = Record(phase, input);
        (parents ??= new Stack<int>()).Push(id);
        return new End(phase, id);
    }

    private sealed class End(string phase, int id) : IDisposable
    {
        public void Dispose()
        {
            Record(phase + "/end", new { begin = id });
            _ = parents!.Pop();
        }
    }
}
