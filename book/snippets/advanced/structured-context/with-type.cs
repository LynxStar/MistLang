#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Config cfg = new Config("production");
        Config t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = cfg;
        try
        {
            Console.WriteLine(cfg.Value);
            string result = Consumers.GetConfig();
            Console.WriteLine(result);
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Config
{
    public string Value;
    public Config(string value)
    {
        this.Value = value;
    }
}

#nullable enable annotations
namespace Snippet;
public class Consumers
{
    public static string GetConfig()
    {
        Config cfg = MistContext.slot0.Value;
        return cfg.Value;
    }
}
