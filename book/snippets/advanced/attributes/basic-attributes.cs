#nullable enable annotations
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Service svc = new Service();
        svc.Run();
    }
}

#nullable enable annotations
namespace Snippet;
[System.SerializableAttribute()]
internal class Config
{
    private string name;
    public Config(string name)
    {
        this.name = name;
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Service
{
    [System.ObsoleteAttribute("use RunV2")]
    public void Run()
    {
        Console.WriteLine("Service.Run called");
    }
}
