#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string GetConfig()
    {
        Config config = MistContext.slot0.Value;
        return config.Connection;
    }
    public static string GetLocale()
    {
        Locale locale = MistContext.slot1.Value;
        return locale.Code;
    }
    public static void Main()
    {
        Config config = new Config("db-connection");
        Config t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = config;
        try
        {
            Locale locale = new Locale("fr-FR");
            Locale t2 = MistContext.slot1.Value;
            MistContext.slot1.Value = locale;
            try
            {
                Console.WriteLine(Program.GetConfig());
                Console.WriteLine(Program.GetLocale());
            }
            finally
            {
                MistContext.slot1.Value = t2;
            }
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
    public string Connection;
    public Config(string connection)
    {
        this.Connection = connection;
    }
}

#nullable enable annotations
namespace Snippet;
public class Locale
{
    public string Code;
    public Locale(string code)
    {
        this.Code = code;
    }
}
