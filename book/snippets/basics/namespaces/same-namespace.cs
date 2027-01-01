#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Namespaces.AppConfig config = new Namespaces.AppConfig("Namespace Demo", "1.0");
        Console.WriteLine(config.Display());
        return 0;
    }
}
