using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace PROFILE_NAMESPACE;

internal static class Probe
{
    private static readonly bool enabled = Environment.GetEnvironmentVariable("MIST_PROFILE_ACTIVE") == "1";
    private static readonly ConcurrentQueue<object[]> rows = new();
    private static readonly AsyncLocal<Scope?> current = new();
    private static readonly long epoch = Stopwatch.GetTimestamp();
    private static readonly DateTime utc = DateTime.UtcNow;
    private static readonly object gate = new();
    private static long serial;
    private static long recorded;
    private static int part;

    static Probe()
    {
        if(enabled)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        }
    }

    internal static Scope? Enter(string site)
    {
        if(!enabled)
        {
            return null;
        }

        var scope = new Scope(site, current.Value);
        current.Value = scope;
        return scope;
    }

    internal static T Init<T>(string site, Func<T> value)
    {
        using var scope = Enter(site);
        return value();
    }

    internal static void Metric(string name, params object[] values)
    {
        if(enabled)
        {
            Record(new object[] { "metric", current.Value?.id ?? 0, name, values });
        }
    }

    internal static T Observe<T>(string name, T value)
    {
        Metric(name, value is not null);
        return value;
    }

    internal static Process? Spawn(string site, Func<Process?> start)
    {
        using var scope = Enter(site);
        var process = start();
        if(enabled)
        {
            Record(new object[] { "spawn", site, Stopwatch.GetTimestamp(), process?.Id ?? 0,
                process?.StartInfo.FileName ?? "", process?.StartInfo.Arguments ?? "" });
        }

        return process;
    }

    internal static bool Spawn(string site, Process process)
    {
        using var scope = Enter(site);
        var result = process.Start();
        if(enabled)
        {
            Record(new object[] { "spawn", site, Stopwatch.GetTimestamp(), result ? process.Id : 0,
                process.StartInfo.FileName, process.StartInfo.Arguments });
        }

        return result;
    }

    private static void Flush()
    {
        lock(gate)
        {
            FlushBatch();
        }
    }

    private static void Record(object[] row)
    {
        rows.Enqueue(row);
        if(Interlocked.Increment(ref recorded) % 4096 == 0)
        {
            Flush();
        }
    }

    private static void FlushBatch()
    {
        var batch = new System.Collections.Generic.List<object[]>();
        var count = rows.Count;
        for(var i = 0; i < count && rows.TryDequeue(out var row); i++)
        {
            batch.Add(row);
        }

        if(batch.Count == 0)
        {
            return;
        }

        var directory = Environment.GetEnvironmentVariable("MIST_PROFILE_DIR")!;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Environment.ProcessId + "-PROFILE_NAMESPACE-" + (++part).ToString("D6") + ".json");
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteNumber("schema", 1);
        writer.WriteNumber("pid", Environment.ProcessId);
        writer.WriteNumber("part", part);
        writer.WriteNumber("recorded", Interlocked.Read(ref recorded));
        writer.WriteNumber("startedScopes", Interlocked.Read(ref serial));
        writer.WriteNumber("pending", rows.Count);
        writer.WriteString("assembly", typeof(Probe).Assembly.GetName().Name);
        writer.WriteNumber("frequency", Stopwatch.Frequency);
        writer.WriteNumber("epoch", epoch);
        writer.WriteString("utc", utc);
        writer.WriteNumber("finish", Stopwatch.GetTimestamp());
        writer.WriteNumber("allocated", GC.GetTotalAllocatedBytes(false));
        writer.WritePropertyName("gc");
        Write(writer, new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) });
        writer.WriteNumber("pauseTicks", GC.GetTotalPauseDuration().Ticks);
        writer.WriteNumber("cpuTicks", Process.GetCurrentProcess().TotalProcessorTime.Ticks);
        writer.WriteBoolean("serverGC", System.Runtime.GCSettings.IsServerGC);
        writer.WriteString("latencyMode", System.Runtime.GCSettings.LatencyMode.ToString());
        writer.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        writer.WriteString("architecture", System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString());
        writer.WritePropertyName("loadedTestLibraries");
        Write(writer, AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name is { } name &&
                (name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("FsCheck", StringComparison.Ordinal)))
            .Select(assembly => assembly.GetName().FullName).ToArray());
        writer.WritePropertyName("rows");
        Write(writer, batch.ToArray());
        writer.WriteEndObject();
    }

    private static void Write(Utf8JsonWriter writer, object? value)
    {
        switch(value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case Array array:
                writer.WriteStartArray();
                foreach(var item in array)
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                throw new InvalidOperationException(value.GetType().FullName);
        }
    }

    internal sealed class Scope : IDisposable
    {
        private readonly Scope? parent;
        private readonly string site;
        internal readonly long id;
        private readonly long start;
        private readonly long allocation;
        private readonly int thread;

        internal Scope(string site, Scope? parent)
        {
            this.site = site;
            this.parent = parent;
            id = Interlocked.Increment(ref serial);
            thread = Environment.CurrentManagedThreadId;
            allocation = GC.GetTotalAllocatedBytes(false);
            start = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            var end = Stopwatch.GetTimestamp();
            var bytes = GC.GetTotalAllocatedBytes(false) - allocation;
            Record(new object[] { id, parent?.id ?? 0, site, thread, start, end, bytes });
            current.Value = parent;
        }
    }
}
