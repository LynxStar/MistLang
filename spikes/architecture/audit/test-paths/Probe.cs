namespace Paths;

public static class Probe
{
    internal static byte[] Hits = [];
    public static void Hit(int id) => Hits[id] = 1;

    public static List<int> Snapshot()
    {
        var ids = new List<int>();
        var i = 0;
        while (Hits.AsSpan(i).IndexOf((byte)1) is var delta && delta >= 0)
        {
            i += delta;
            ids.Add(i++);
        }

        return ids;
    }
}
