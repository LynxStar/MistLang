using Standard;

namespace Snippet;

public class Config
{
    public string Connection;

    public Config(string connection)
    {
        this.Connection = "";
        this.Connection = connection;
    }
}

public class Locale
{
    public string Code;

    public Locale(string code)
    {
        this.Code = "";
        this.Code = code;
    }
}

public class Program
{
    public static string GetConfig()
    {
        var config = (Config)MistContext.Peek<Config>();
        return config.Connection;
    }

    public static string GetLocale()
    {
        var locale = (Locale)MistContext.Peek<Locale>();
        return locale.Code;
    }

    public static void Main()
    {
        {
            var config = new Config("db-connection");
            MistContext.Push<Config>(config);
            try
            {
                {
                    var locale = new Locale("fr-FR");
                    MistContext.Push<Locale>(locale);
                    try
                    {
                        System.Console.WriteLine(GetConfig());
                        System.Console.WriteLine(GetLocale());
                    }
                    finally
                    {
                        MistContext.Pop<Locale>();
                    }
                }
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
