#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ValueTuple<int, int> t1 = new System.ValueTuple<int, int>(100, 200);
        int u = t1.Item1;
        int v = t1.Item2;
        string t2 = MistText.Format(u);
        string t3 = MistText.Format(v);
        Console.WriteLine(((("u=" + t2) + " v=") + t3));
        return 0;
    }
}
