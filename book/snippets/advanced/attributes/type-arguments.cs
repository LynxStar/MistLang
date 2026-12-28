#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("Type literal arg: [DebuggerTypeProxy(List<int>)]");
        Console.WriteLine("Generic type arg: [Tagged<int>]");
    }
}

#nullable enable annotations
namespace Snippet;
[System.Diagnostics.DebuggerTypeProxyAttribute(typeof(System.Collections.Generic.List<int>))]
internal class CustomList
{
}

#nullable enable annotations
namespace Snippet;
[TaggedAttribute_Of_Int32()]
internal class TypedConfig
{
}

#nullable enable annotations
namespace Snippet;
public class TaggedAttribute_Of_Int32 : System.Attribute
{
}
