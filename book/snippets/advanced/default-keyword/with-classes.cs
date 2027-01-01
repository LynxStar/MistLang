#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Config t1 = new Config();
        t1.Label = "";
        Config cfg = t1;
        string t3 = MistText.Format(cfg.MaxRetries);
        string t5 = MistText.Format(cfg.Verbose);
        string t6 = cfg.Label;
        Console.WriteLine(((((("MaxRetries=" + t3) + " Verbose=") + t5) + " Label=") + t6));
    }
}

#nullable enable annotations
namespace Snippet;
public class Config
{
    public int MaxRetries;
    public bool Verbose;
    public string Label;
}
