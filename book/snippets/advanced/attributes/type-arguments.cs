using global::Standard;
using global::System;
using global::System.Collections.Generic;
using global::System.Diagnostics;

namespace Snippet;

[global::System.Diagnostics.DebuggerTypeProxyAttribute(typeof(global::System.Collections.Generic.List<int>))]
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

public class TaggedAttribute<T> : global::System.Attribute
{
}

[global::Snippet.TaggedAttribute<int>]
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
        global::System.Console.WriteLine("Type literal arg: [DebuggerTypeProxy(List<int>)]");
        global::System.Console.WriteLine("Generic type arg: [Tagged<int>]");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
