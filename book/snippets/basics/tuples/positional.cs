#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ValueTuple<int, string> pair = new System.ValueTuple<int, string>(42, "forty-two");
        string t2 = MistText.Format(pair.Item1);
        string t3 = pair.Item2;
        Console.WriteLine(((("pair.Item1=" + t2) + " pair.Item2=") + t3));
        return 0;
    }
}
