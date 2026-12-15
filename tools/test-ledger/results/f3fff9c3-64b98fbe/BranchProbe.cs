using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Mist.Backends.CSharpTranspiler;

internal static class MistBranchProbe
{
    private static int sequence;
    private static int objectSequence;
    private static readonly ConditionalWeakTable<object, Identity> identities = new();
    private sealed record Identity(int Value);
    public static int ObjectIdentity(object value)
    {
        return identities.GetValue(value, _ => new Identity(Interlocked.Increment(ref objectSequence))).Value;
    }
    private static readonly object gate = new();
    public static void Record(int call, string branch, object data)
    {
        var directory = Environment.GetEnvironmentVariable("MIST_BRANCH_PROBE");
        if(directory is null) { return; }
        Directory.CreateDirectory(directory);
        var line = JsonSerializer.Serialize(new { pid = Environment.ProcessId, call, branch, data });
        lock(gate) { File.AppendAllText(Path.Combine(directory, $"{Environment.ProcessId}.jsonl"), line + "\n"); }
    }
    public static object FileIdentity(string path, bool source = false)
    {
        return new { path, exists = File.Exists(path), bytes = File.Exists(path) ? new FileInfo(path).Length : (long?)null,
            sha256 = File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : null,
            text = source && File.Exists(path) ? File.ReadAllText(path) : null };
    }
    public static object References(IEnumerable<Microsoft.CodeAnalysis.MetadataReference> references)
    {
        return references.Select(reference => new { identity = ObjectIdentity(reference), reference.Display, reference.Properties.Kind, reference.Properties.Aliases, reference.Properties.EmbedInteropTypes,
            file = reference.Display is { } path && File.Exists(path) ? FileIdentity(path) : null }).ToArray();
    }
    public static Scope Begin(string project, string bin, object options)
    {
        var call = Interlocked.Increment(ref sequence);
        Record(call, "begin", new { project, bin, options, binExisted = Directory.Exists(bin),
            callers = new StackTrace().GetFrames().Select(frame => frame.GetMethod()).Where(method => method?.DeclaringType?.Assembly.GetName().Name is "Mist.Tests" or "Mist.Core")
                .Select(method => $"{method!.DeclaringType!.FullName}.{method.Name}").ToArray() });
        return new Scope(call, bin);
    }
    internal sealed class Scope(int call, string bin) : IDisposable
    {
        public void Mark(string branch, object data) { Record(call, branch, data); }
        public void Dispose()
        {
            Mark("end", new { files = Directory.Exists(bin) ? Directory.GetFiles(bin, "*", SearchOption.AllDirectories).Select(path => FileIdentity(path)).ToArray() : [] });
        }
    }
}
