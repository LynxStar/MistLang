using global::Standard;

namespace Snippets;

public class Logger
{
    private string Name;
    private bool Flushed;

    public Logger(string name)
    {
        this.Name = "";
        this.Flushed = default(bool);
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
        global::System.Console.WriteLine($"Logger({this.Name}) flushed");
    }

    public void Log(string msg)
    {
        global::System.Console.WriteLine($"[{this.Name}] {msg}");
    }
}

public class Program
{
    public static void Main()
    {
        global::Snippets.Logger logger = new global::Snippets.Logger("app");
        try
        {
            global::Snippets.Logger alias = logger;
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

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
