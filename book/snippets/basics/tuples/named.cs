#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ValueTuple<int, int> point = new System.ValueTuple<int, int>(3, 4);
        string t2 = MistText.Format(point.Item1);
        string t4 = MistText.Format(point.Item2);
        Console.WriteLine(((("point.x=" + t2) + " point.y=") + t4));
        string t9 = MistText.Format(point.Item1);
        string t11 = MistText.Format(point.Item2);
        Console.WriteLine(((("positional: Item1=" + t9) + " Item2=") + t11));
        return 0;
    }
}
