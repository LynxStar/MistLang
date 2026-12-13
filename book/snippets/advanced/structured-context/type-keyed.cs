using global::Standard;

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
        var config = (global::Snippet.Config)global::MistContext.Peek<global::Snippet.Config>();
        return config.Connection;
    }

    public static string GetLocale()
    {
        var locale = (global::Snippet.Locale)global::MistContext.Peek<global::Snippet.Locale>();
        return locale.Code;
    }

    public static void Main()
    {
        {
            var config = new global::Snippet.Config("db-connection");
            global::MistContext.Push<global::Snippet.Config>(config);
            try
            {
                {
                    var locale = new global::Snippet.Locale("fr-FR");
                    global::MistContext.Push<global::Snippet.Locale>(locale);
                    try
                    {
                        global::System.Console.WriteLine(GetConfig());
                        global::System.Console.WriteLine(GetLocale());
                    }
                    finally
                    {
                        global::MistContext.Pop<global::Snippet.Locale>();
                    }
                }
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
