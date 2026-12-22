using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace OWNER_NAMESPACE;

// MIST-3043 temporary owner-thread allocation counters. Every bracket reads
// GC.GetAllocatedBytesForCurrentThread on entry and exit and adds the difference to a
// per-thread long[] that exists before the entry reading, so a bracket allocates nothing itself.
// Sites 0-4 are the zero and known-size controls, run once when the first bracket is entered.
internal static class Owner
{
    private const int Sites = OWNER_SITE_COUNT;
    private const int Fields = 6;
    private const int Controls = 1000;
    private static readonly string? directory = Environment.GetEnvironmentVariable("MIST3043_OWNER_DIR");
    private static readonly bool enabled = !string.IsNullOrEmpty(directory);
    private static readonly List<Local> locals = new();
    private static long mismatches;
    private static object? sink;

    [ThreadStatic]
    private static Local? local;

    static Owner()
    {
        if(!enabled)
        {
            return;
        }

        for(var i = 0; i < Controls; i++)
        {
            Enter(0).Dispose();
            using(Enter(1))
            {
                sink = new object();
            }

            using(Enter(2))
            {
                using(Enter(3))
                {
                    sink = new object();
                }

                sink = new object();
            }

            sink = Init<byte[]>(4, static () => new byte[100]);
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    internal static Scope Enter(int site)
    {
        if(!enabled)
        {
            return default;
        }

        var store = local ?? Create();
        store.Depth++;
        return new Scope(store, site, false, GC.GetAllocatedBytesForCurrentThread());
    }

    internal static Scope EnterBody(int site)
    {
        if(!enabled)
        {
            return default;
        }

        var store = local ?? Create();
        store.BodyDepth++;
        return new Scope(store, site, true, GC.GetAllocatedBytesForCurrentThread());
    }

    internal static void Count(int site)
    {
        if(enabled)
        {
            (local ?? Create()).Cells[site * Fields]++;
        }
    }

    internal static T Init<T>(int site, Func<T> value)
        where T : allows ref struct
    {
        using var scope = Enter(site);
        return value();
    }

    private static Local Create()
    {
        var store = new Local();
        lock(locals)
        {
            locals.Add(store);
        }

        local = store;
        return store;
    }

    private static void Flush()
    {
        try
        {
            var total = new long[Sites * Fields];
            int threads;
            lock(locals)
            {
                threads = locals.Count;
                foreach(var store in locals)
                {
                    for(var site = 0; site < Sites; site++)
                    {
                        var at = site * Fields;
                        if(store.Cells[at] == 0)
                        {
                            continue;
                        }

                        total[at + 4] = total[at] == 0 ? store.Cells[at + 4] : Math.Min(total[at + 4], store.Cells[at + 4]);
                        total[at + 5] = Math.Max(total[at + 5], store.Cells[at + 5]);
                        for(var field = 0; field < 4; field++)
                        {
                            total[at + field] += store.Cells[at + field];
                        }
                    }
                }
            }

            var text = new StringBuilder();
            text.Append("#schema=1;assembly=OWNER_ASSEMBLY;pid=").Append(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            text.Append(";sites=").Append(Sites.ToString(CultureInfo.InvariantCulture));
            text.Append(";threads=").Append(threads.ToString(CultureInfo.InvariantCulture));
            text.Append(";mismatches=").Append(Interlocked.Read(ref mismatches).ToString(CultureInfo.InvariantCulture));
            text.Append(";process_allocated=").Append(GC.GetTotalAllocatedBytes(false).ToString(CultureInfo.InvariantCulture)).Append('\n');
            text.Append("site,count,inclusive,outermost,outermost_in_body,min,max\n");
            for(var site = 0; site < Sites; site++)
            {
                var at = site * Fields;
                if(total[at] == 0)
                {
                    continue;
                }

                text.Append(site.ToString(CultureInfo.InvariantCulture));
                for(var field = 0; field < Fields; field++)
                {
                    text.Append(',').Append(total[at + field].ToString(CultureInfo.InvariantCulture));
                }

                text.Append('\n');
            }

            text.Append("#complete\n");
            File.WriteAllText(Path.Combine(directory!, "owner-OWNER_ASSEMBLY-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".csv"), text.ToString());
        }
        catch(Exception)
        {
        }
    }

    internal sealed class Local
    {
        internal readonly long[] Cells = new long[Sites * Fields];
        internal int Depth;
        internal int BodyDepth;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly Local? store;
        private readonly int site;
        private readonly bool body;
        private readonly long start;

        internal Scope(Local store, int site, bool body, long start)
        {
            this.store = store;
            this.site = site;
            this.body = body;
            this.start = start;
        }

        public void Dispose()
        {
            if(store is null)
            {
                return;
            }

            var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            if(!ReferenceEquals(store, local))
            {
                Interlocked.Increment(ref mismatches);
                return;
            }

            var cells = store.Cells;
            var at = site * Fields;
            if(cells[at]++ == 0)
            {
                cells[at + 4] = bytes;
                cells[at + 5] = bytes;
            }
            else
            {
                if(bytes < cells[at + 4])
                {
                    cells[at + 4] = bytes;
                }

                if(bytes > cells[at + 5])
                {
                    cells[at + 5] = bytes;
                }
            }

            cells[at + 1] += bytes;
            if(body)
            {
                if(--store.BodyDepth == 0)
                {
                    cells[at + 2] += bytes;
                }
            }
            else if(--store.Depth == 0)
            {
                cells[at + 2] += bytes;
                if(store.BodyDepth > 0)
                {
                    cells[at + 3] += bytes;
                }
            }
        }
    }
}
