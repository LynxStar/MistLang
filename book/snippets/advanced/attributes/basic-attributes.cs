using Standard;
using System;

namespace Snippet;

[SerializableAttribute]
internal class Config
{
    private string name;

    public Config(string name)
    {
        this.name = "";
        this.name = name;
    }
}

internal class Service
{
    [ObsoleteAttribute("use RunV2")]
    public void Run()
    {
        Console.WriteLine("Service.Run called");
    }

    public Service()
    {
    }

    public static Service __CreateDefault()
    {
        return new Service();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        Service svc = new Service();
        svc.Run();
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
