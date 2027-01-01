#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Snippet.Color a = new Snippet.Color(255, 0, 0);
        Snippet.Color b = a;
        b.r = 0;
        string t2 = MistText.Format(a.r);
        string t4 = MistText.Format(b.r);
        Console.WriteLine(((("a.r=" + t2) + " b.r=") + t4));
        Snippet.Point p1 = new Snippet.Point(3, 4);
        Snippet.Point p2 = p1;
        return 0;
    }
}
