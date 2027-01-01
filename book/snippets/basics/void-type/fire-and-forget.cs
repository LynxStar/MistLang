#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        void PrintMessage(string msg)
        {
            Console.WriteLine(msg);
        }
        PrintMessage("fire-and-forget call");
        return 0;
    }
}
