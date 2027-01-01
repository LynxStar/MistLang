#nullable enable annotations
using Console = System.Console;
namespace Snippet;
[MarkAttribute()]
public class Program
{
    [MarkAttribute()]
    public static void Main(string[] args)
    {
        Console.WriteLine("marked");
    }
}

#nullable enable annotations
namespace Snippet;
[System.AttributeUsageAttribute((System.AttributeTargets.Class | System.AttributeTargets.Method))]
public class MarkAttribute : System.Attribute
{
}
