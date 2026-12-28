#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine((("Received " + MistText.Format(args.Length)) + " arguments"));
        if ((args.Length > 0))
        {
            Console.WriteLine(("First argument: " + args[0]));
        }
        return 0;
    }
}
