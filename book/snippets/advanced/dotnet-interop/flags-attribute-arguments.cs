using Standard;
using System;

namespace Snippet;

[AttributeUsageAttribute((AttributeTargets.Class | AttributeTargets.Method))]
public class MarkAttribute : Attribute
{
}

[MarkAttribute]
public class Program
{
    [MarkAttribute]
    public static void Main(string[] args)
    {
        Console.WriteLine("marked");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
