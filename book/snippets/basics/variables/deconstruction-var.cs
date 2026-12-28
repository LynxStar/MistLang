#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ValueTuple<int, int> t1 = new System.ValueTuple<int, int>(10, 20);
        int a = t1.Item1;
        int b = t1.Item2;
        string t2 = MistText.Format(a);
        string t3 = MistText.Format(b);
        Console.WriteLine(((("a=" + t2) + " b=") + t3));
        return 0;
    }
}
