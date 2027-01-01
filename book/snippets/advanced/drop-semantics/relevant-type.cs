#nullable enable annotations
namespace Snippets;
public class Program
{
    public static void Main()
    {
        Logger logger = new Logger("app");
        try
        {
            Logger alias = logger;
            try
            {
                alias.Log("hello");
                logger.Log("world");
            }
            finally
            {
                alias.Drop();
            }
        }
        finally
        {
            logger.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Logger
{
    private string Name;
    private bool Flushed;
    public Logger(string name)
    {
        this.Name = name;
        this.Flushed = false;
    }
    public void Drop()
    {
        if (this.Flushed)
        {
            return;
        }
        this.Flushed = true;
        Console.WriteLine((("Logger(" + this.Name) + ") flushed"));
    }
    public void Log(string msg)
    {
        string t1 = this.Name;
        string t2 = msg;
        Console.WriteLine(((("[" + t1) + "] ") + t2));
    }
}
