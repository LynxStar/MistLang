#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        string text = "Hello, world";
        string hello = text[new System.Range(new System.Index(0, false), new System.Index(5, false))];
        string world = text[new System.Range(new System.Index(7, false), new System.Index(0, true))];
        Console.WriteLine(("hello=" + hello));
        Console.WriteLine(("world=" + world));
        Console.WriteLine(("last=" + MistText.Format(text[new System.Index(1, true)])));
        return 0;
    }
}
