#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        void DoNothing()
        {
            return;
        }
        DoNothing();
        System.ValueTuple result = default(System.ValueTuple);
        string t1 = "Void";
        Console.WriteLine(("DoNothing() returned: " + t1));
        return 0;
    }
}
