#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        if ((args.Length == 0))
        {
            Console.WriteLine("Error: no arguments provided");
            return 1;
        }
        Console.WriteLine(("Processing: " + args[0]));
        return 0;
    }
}
