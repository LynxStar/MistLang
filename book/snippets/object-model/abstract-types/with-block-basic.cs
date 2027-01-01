#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Logger logger = new Logger();
        INamed named = ((INamed)logger);
        Console.WriteLine(named.Name());
    }
}

#nullable enable annotations
namespace Snippet;
public interface INamed
{
    public string Name();
}

#nullable enable annotations
namespace Snippet;
public class Logger : INamed
{
    public string GetLabel()
    {
        return "SystemLogger";
    }
    string INamed.Name()
    {
        return this.GetLabel();
    }
}
