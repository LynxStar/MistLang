using global::Standard;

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
        var cfg = (global::Snippet.Config)global::MistContext.Peek<global::Snippet.Config>();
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
            var __e1 = new global::Snippet.Config("discarded-binding");
            global::MistContext.Push<global::Snippet.Config>(__e1);
            try
            {
                string result = global::Snippet.Consumers.GetConfig();
                global::System.Console.WriteLine(result);
            }
            finally
            {
                global::MistContext.Pop<global::Snippet.Config>();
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
