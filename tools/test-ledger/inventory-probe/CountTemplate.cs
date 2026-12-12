using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

internal static class MistInventoryCount
{
    private static readonly ConcurrentDictionary<string, long> Counts = new();

    static MistInventoryCount()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            var directory = Environment.GetEnvironmentVariable("MIST_INVENTORY_COUNTS");
            if(directory is null)
            {
                return;
            }

            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".txt"),
                Counts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Key)) + "\t" + p.Value.ToString(CultureInfo.InvariantCulture)));
        };
    }

    internal static T Observe<T>(string site, T value)
    {
        Counts.AddOrUpdate(site, 1, (_, count) => count + 1);
        return value;
    }
}
