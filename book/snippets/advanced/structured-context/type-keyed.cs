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
        var config = (Snippet.Config)MistContext.Peek<Snippet.Config>();
        return config.Connection;
    }

    public static string GetLocale()
    {
        var locale = (Snippet.Locale)MistContext.Peek<Snippet.Locale>();
        return locale.Code;
    }

    public static void Main()
    {
        {
            var config = new Snippet.Config("db-connection");
            MistContext.Push<Snippet.Config>(config);
            try
            {
                {
                    var locale = new Snippet.Locale("fr-FR");
                    MistContext.Push<Snippet.Locale>(locale);
                    try
                    {
                        System.Console.WriteLine(GetConfig());
                        System.Console.WriteLine(GetLocale());
                    }
                    finally
                    {
                        MistContext.Pop<Snippet.Locale>();
                    }
                }
            }
            finally
            {
                MistContext.Pop<Snippet.Config>();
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
