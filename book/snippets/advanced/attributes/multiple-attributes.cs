#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("Multiple attributes in one list: [Serializable, Obsolete]");
        Console.WriteLine("Multiple attribute lists: [Serializable] [Obsolete]");
    }
}

#nullable enable annotations
namespace Snippet;
[System.SerializableAttribute()]
[System.ObsoleteAttribute("combined")]
internal class Legacy
{
}

#nullable enable annotations
namespace Snippet;
[System.SerializableAttribute()]
[System.ObsoleteAttribute("use NewService")]
internal class OldService
{
}
