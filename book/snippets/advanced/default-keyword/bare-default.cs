using global::Standard;

namespace Snippet;

public class Config
{
    public int MaxRetries;
    public bool Verbose;
    public string Label;

    public Config()
    {
        this.MaxRetries = default(int);
        this.Verbose = default(bool);
        this.Label = "";
    }

    public static Config __CreateDefault()
    {
        return new Config();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Config inferred = global::Snippet.Config.__CreateDefault();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"MaxRetries={inferred.MaxRetries} Verbose={inferred.Verbose} Label={inferred.Label}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
