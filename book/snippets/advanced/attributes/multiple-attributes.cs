using global::Standard;
using global::System;

namespace Snippet;

[global::System.SerializableAttribute]
[global::System.ObsoleteAttribute("combined")]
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

[global::System.SerializableAttribute]
[global::System.ObsoleteAttribute("use NewService")]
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
        global::System.Console.WriteLine("Multiple attributes in one list: [Serializable, Obsolete]");
        global::System.Console.WriteLine("Multiple attribute lists: [Serializable] [Obsolete]");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
