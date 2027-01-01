#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ValueTuple<System.ValueTuple<int, int>, string> nested = new System.ValueTuple<System.ValueTuple<int, int>, string>(new System.ValueTuple<int, int>(1, 2), "label");
        string t3 = MistText.Format(nested.Item1.Item1);
        string t5 = MistText.Format(nested.Item1.Item2);
        string t6 = nested.Item2;
        Console.WriteLine(((((("inner=(" + t3) + ", ") + t5) + ") outer=") + t6));
        return 0;
    }
}
