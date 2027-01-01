#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Config prod = new Config("production");
        Config t1 = ((Config)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Config)));
        t1.Environment = "development";
        t1.MaxRetries = 1;
        Config dev = t1;
        string t2 = prod.Environment;
        string t4 = MistText.Format(prod.MaxRetries);
        Console.WriteLine(((("new: env=" + t2) + " retries=") + t4));
        string t8 = dev.Environment;
        string t10 = MistText.Format(dev.MaxRetries);
        Console.WriteLine(((("default: env=" + t8) + " retries=") + t10));
    }
}

#nullable enable annotations
namespace Snippet;
public class Config
{
    public string Environment;
    public int MaxRetries;
    public Config(string env)
    {
        this.Environment = env;
        this.MaxRetries = 3;
    }
}
