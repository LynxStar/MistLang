#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int flags = 165;
        int mask = 240;
        string t1 = MistText.Format(flags);
        string t2 = MistText.Format(mask);
        Console.WriteLine(((("flags=" + t1) + ", mask=") + t2));
        return 0;
    }
}
