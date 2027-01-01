#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String x = new Union_Int32_String("Standard.Int32", ((object)42));
        Union_Int32_String y = new Union_Int32_String("Standard.String", ((object)"hello"));
        Console.WriteLine("x holds an int");
        Console.WriteLine("y holds a string");
    }
}
