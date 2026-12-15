using Standard;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Snippet;

[DebuggerTypeProxyAttribute(typeof(List<int>))]
internal class CustomList
{
    public CustomList()
    {
    }

    public static CustomList __CreateDefault()
    {
        return new CustomList();
    }
}

public class TaggedAttribute<T> : Attribute
{
}

[TaggedAttribute<int>]
internal class TypedConfig
{
    public TypedConfig()
    {
    }

    public static TypedConfig __CreateDefault()
    {
        return new TypedConfig();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("Type literal arg: [DebuggerTypeProxy(List<int>)]");
        Console.WriteLine("Generic type arg: [Tagged<int>]");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
