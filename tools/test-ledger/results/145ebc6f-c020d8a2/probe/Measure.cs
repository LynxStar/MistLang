using System.Diagnostics;

static class Measure
{
    internal const int Repetitions = 16;
    internal const int Samples = 5;
    internal static object Run(string scope, string operation, Func<Func<long>> prepare)
    {
        var rows = new List<object>();
        for(var sample = -1; sample < Samples; sample++)
        {
            var jobs = Enumerable.Range(0, Repetitions).Select(_ => prepare()).ToArray();
            long checksum = 0;
            var thread = Environment.CurrentManagedThreadId;
            var g0 = GC.CollectionCount(0);
            var g1 = GC.CollectionCount(1);
            var g2 = GC.CollectionCount(2);
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var started = Stopwatch.GetTimestamp();
            foreach(var job in jobs) { checksum += job(); }
            var ticks = Stopwatch.GetTimestamp() - started;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if(thread != Environment.CurrentManagedThreadId) { throw new InvalidOperationException("Owner thread changed"); }
            rows.Add(new { sample, warmup = sample == -1, repetitions = Repetitions, thread, bytes = allocated, ticks, checksum,
                collections = new[] { GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2 } });
        }
        return new { scope, operation, rows };
    }
}
