using global::Standard;
using global::System;

namespace Snippet;

[global::System.SerializableAttribute]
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
    [global::System.ObsoleteAttribute("use RunV2")]
    public void Run()
    {
        global::System.Console.WriteLine("Service.Run called");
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
        global::Snippet.Service svc = new global::Snippet.Service();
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
