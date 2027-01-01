#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int i = 42;
        string interp = ("The answer is " + MistText.Format(i));
        string interpExpr = ("Doubled: " + MistText.Format((i * 2)));
        Console.WriteLine(interp);
        Console.WriteLine(interpExpr);
        return 0;
    }
}
