using Standard;

namespace Snippet;

public class Config
{
    public string Value;

    public Config(string value)
    {
        this.Value = "";
        this.Value = value;
    }
}

public class Consumers
{
    public static string GetConfig()
    {
        var cfg = (Config)MistContext.Peek<Config>();
        return cfg.Value;
    }

    public Consumers()
    {
    }

    public static Consumers __CreateDefault()
    {
        return new Consumers();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        {
            var cfg = new Config("production");
            MistContext.Push<Config>(cfg);
            try
            {
                System.Console.WriteLine(cfg.Value);
                string result = Consumers.GetConfig();
                System.Console.WriteLine(result);
            }
            finally
            {
                MistContext.Pop<Config>();
            }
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
