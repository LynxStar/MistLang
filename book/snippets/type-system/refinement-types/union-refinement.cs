#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int t1 = 5;
        Union_Byte_Int32 childAge = new Union_Byte_Int32("Standard.Int32", ((object)t1));
        int t2 = 50;
        Union_Byte_Int32 byteVal = new Union_Byte_Int32("Standard.Int32", ((object)t2));
        Console.WriteLine(("childAge = " + MistText.Format(childAge)));
        Console.WriteLine(("byteVal = " + MistText.Format(byteVal)));
    }
}
