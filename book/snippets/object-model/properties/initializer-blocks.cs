using global::Standard;

namespace Snippet;

public class Config
{
    public Config()
    {
        this.Timeout = 0;
        this.Verbose = false;
        this.Name = "";
    }

    public int Timeout { get; set; } = 0;

    public bool Verbose { get; set; } = false;

    public string Name { get; set; } = "";
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Config cfg = new global::Snippet.Config() { Timeout = 60, Verbose = true, Name = "production" };
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Timeout={cfg.Timeout}, Name={cfg.Name}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
