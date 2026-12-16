using Standard;
using System;

namespace Snippet;

[SerializableAttribute]
[ObsoleteAttribute("combined")]
internal class Legacy
{
    public Legacy()
    {
    }

    public static Legacy __CreateDefault()
    {
        return new Legacy();
    }
}

[SerializableAttribute]
[ObsoleteAttribute("use NewService")]
internal class OldService
{
    public OldService()
    {
    }

    public static OldService __CreateDefault()
    {
        return new OldService();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("Multiple attributes in one list: [Serializable, Obsolete]");
        Console.WriteLine("Multiple attribute lists: [Serializable] [Obsolete]");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
