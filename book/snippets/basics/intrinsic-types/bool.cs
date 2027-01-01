#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        bool flag = true;
        bool done = false;
        string t1 = MistText.Format(flag);
        string t2 = MistText.Format(done);
        Console.WriteLine(((("flag=" + t1) + " done=") + t2));
        return 0;
    }
}
