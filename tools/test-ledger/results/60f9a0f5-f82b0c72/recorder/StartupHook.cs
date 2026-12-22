using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Text;
using System.Threading;

// MIST-3043 end-of-process GC recorder, loaded through DOTNET_STARTUP_HOOKS so that no Source or
// Test byte changes. Mode "end" reads the runtime's own counters once at ProcessExit. Mode
// "timeline" additionally samples the same counters on a timer and asks the runtime for its
// tiered-compilation settings event. Nothing is written to stdout or stderr.
internal static class StartupHook
{
    private static readonly long started = Stopwatch.GetTimestamp();
    private static readonly DateTime startedUtc = DateTime.UtcNow;
    private static string directory = "";
    private static string stem = "";
    private static Timer? timer;
    private static StreamWriter? timeline;
    private static TieringListener? listener;
    private static int finished;
    private static readonly object gate = new();

    public static void Initialize()
    {
        try
        {
            var target = Environment.GetEnvironmentVariable("MIST3043_GC_DIR");
            if(string.IsNullOrEmpty(target))
            {
                return;
            }

            directory = target;
            stem = Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + startedUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(directory, "start-" + stem + ".txt"), "");
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Finish();
            if(Environment.GetEnvironmentVariable("MIST3043_GC_MODE") == "timeline")
            {
                timeline = new StreamWriter(Path.Combine(directory, "timeline-" + stem + ".csv")) { AutoFlush = true };
                timeline.WriteLine("elapsed_ticks,allocated,gen0,gen1,gen2,pause_ticks");
                listener = new TieringListener();
                timer = new Timer(_ => Sample(), null, 250, 250);
            }
        }
        catch(Exception)
        {
        }
    }

    private static void Sample()
    {
        try
        {
            var writer = timeline;
            if(writer is null)
            {
                return;
            }

            lock(gate)
            {
                if(finished == 0)
                {
                    writer.WriteLine(Row());
                }
            }
        }
        catch(Exception)
        {
        }
    }

    private static string Row()
    {
        return string.Join(",", new[]
        {
            Stopwatch.GetTimestamp() - started, GC.GetTotalAllocatedBytes(false), GC.CollectionCount(0), GC.CollectionCount(1),
            GC.CollectionCount(2), GC.GetTotalPauseDuration().Ticks
        }.Select(v => v.ToString(CultureInfo.InvariantCulture)));
    }

    private static void Finish()
    {
        try
        {
            var text = new StringBuilder();
            void Add(string key, object? value) => text.Append(key).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\n');
            Add("schema", 1);
            Add("pid", Environment.ProcessId);
            Add("started_utc_ticks", startedUtc.Ticks);
            Add("elapsed_ticks", Stopwatch.GetTimestamp() - started);
            Add("stopwatch_frequency", Stopwatch.Frequency);
            Add("allocated_bytes", GC.GetTotalAllocatedBytes(false));
            Add("gen0", GC.CollectionCount(0));
            Add("gen1", GC.CollectionCount(1));
            Add("gen2", GC.CollectionCount(2));
            Add("pause_ticks", GC.GetTotalPauseDuration().Ticks);
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            Add("last_gc_index", info.Index);
            Add("pause_time_percentage", info.PauseTimePercentage);
            Add("heap_size_bytes", info.HeapSizeBytes);
            Add("total_committed_bytes", info.TotalCommittedBytes);
            Add("server_gc", GCSettings.IsServerGC);
            Add("latency_mode", GCSettings.LatencyMode);
            Add("processor_count", Environment.ProcessorCount);
            Add("jit_methods", System.Runtime.JitInfo.GetCompiledMethodCount(false));
            Add("jit_il_bytes", System.Runtime.JitInfo.GetCompiledILBytes(false));
            Add("jit_ticks", System.Runtime.JitInfo.GetCompilationTime(false).Ticks);
            Add("mode", Environment.GetEnvironmentVariable("MIST3043_GC_MODE") ?? "end");
            Add("tiering_settings", listener?.Settings ?? "not requested");
            Add("base_directory", AppContext.BaseDirectory);
            Add("entry_assembly", System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name);
            Add("framework", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            Add("command_line", string.Join("\u001f", Environment.GetCommandLineArgs()));
            foreach(var pair in GC.GetConfigurationVariables().OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                Add("gcconfig." + pair.Key, pair.Value);
            }

            foreach(var name in new[]
            {
                "System.GC.Server", "System.GC.Concurrent", "System.GC.RetainVM", "System.GC.HeapCount", "System.GC.ConserveMemory",
                "System.GC.DynamicAdaptationMode", "System.Runtime.TieredCompilation", "System.Runtime.TieredCompilation.QuickJit",
                "System.Runtime.TieredCompilation.QuickJitForLoops", "System.Runtime.TieredCompilation.BackgroundWorkerTimeoutMs",
                "System.Runtime.TieredPGO"
            })
            {
                Add("appcontext." + name, AppContext.GetData(name) ?? "<absent>");
            }

            foreach(var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().OrderBy(n => n, StringComparer.Ordinal))
            {
                var runtime = name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("COMPlus_", StringComparison.OrdinalIgnoreCase);
                var relevant = new[] { "gc", "Tiered", "TC_", "JIT", "ReadyToRun", "OSR", "PGO" }.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
                if(runtime && relevant)
                {
                    Add("env." + name, Environment.GetEnvironmentVariable(name));
                }
            }

            foreach(var name in AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name ?? "").Where(n =>
                        n.EndsWith(".Tests", StringComparison.Ordinal) || n.StartsWith("xunit.", StringComparison.Ordinal) || n == "testhost").OrderBy(n => n, StringComparer.Ordinal))
            {
                Add("loaded", name);
            }

            using(var process = Process.GetCurrentProcess())
            {
                Add("cpu_ticks", process.TotalProcessorTime.Ticks);
                Add("process_start_utc_ticks", process.StartTime.ToUniversalTime().Ticks);
            }

            var writer = timeline;
            if(writer is not null)
            {
                lock(gate)
                {
                    finished = 1;
                    writer.WriteLine(Row());
                    writer.Dispose();
                }
            }

            Add("complete", 1);
            File.WriteAllText(Path.Combine(directory, "gc-" + stem + ".txt"), text.ToString());
        }
        catch(Exception)
        {
        }
    }

    private sealed class TieringListener : EventListener
    {
        private readonly long[] counts = new long[6];
        private long rejitted;

        public string Settings => string.Join(";", new[]
        {
            "settings280:" + Interlocked.Read(ref counts[0]), "pause281:" + Interlocked.Read(ref counts[1]),
            "resume282:" + Interlocked.Read(ref counts[2]), "backgroundJitStart283:" + Interlocked.Read(ref counts[3]),
            "backgroundJitStop284:" + Interlocked.Read(ref counts[4]), "other:" + Interlocked.Read(ref counts[5]),
            "jittedMethodCountSum:" + Interlocked.Read(ref rejitted)
        });

        protected override void OnEventSourceCreated(EventSource source)
        {
            if(source.Name == "Microsoft-Windows-DotNETRuntime")
            {
                EnableEvents(source, EventLevel.Informational, (EventKeywords)0x1000000000);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            var slot = data.EventId is >= 280 and <= 284 ? data.EventId - 280 : 5;
            Interlocked.Increment(ref counts[slot]);
            if(data.EventId == 284 && data.Payload is not null && data.PayloadNames is not null)
            {
                var index = data.PayloadNames.IndexOf("JittedMethodCount");
                if(index >= 0)
                {
                    Interlocked.Add(ref rejitted, Convert.ToInt64(data.Payload[index], CultureInfo.InvariantCulture));
                }
            }
        }
    }
}
