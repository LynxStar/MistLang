using global::Standard;

namespace Snippet;

public class Config
{
    public string Environment;
    public int MaxRetries;

    public Config(string env)
    {
        this.Environment = "";
        this.MaxRetries = default(int);
        this.Environment = env;
        this.MaxRetries = 3;
    }

    protected Config(global::Mist.Emission.CSharp.__DefaultInit marker)
    {
        this.Environment = "development";
        this.MaxRetries = 1;
    }

    public static Config __CreateDefault()
    {
        return new Config(default(global::Mist.Emission.CSharp.__DefaultInit));
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Config prod = new global::Snippet.Config("production");
        global::Snippet.Config dev = global::Snippet.Config.__CreateDefault();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"new: env={prod.Environment} retries={prod.MaxRetries}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"default: env={dev.Environment} retries={dev.MaxRetries}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
