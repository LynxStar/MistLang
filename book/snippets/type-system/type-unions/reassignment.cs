#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String value = new Union_Int32_String("Standard.Int32", ((object)1));
        Console.WriteLine("before: assigned int");
        value = new Union_Int32_String("Standard.String", ((object)"switched"));
        string s = default(string);
        {
            Union_Int32_String t2 = value;
            bool t3 = (t2.Payload is string);
            if (t3)
            {
                s = ((string)t2.Payload);
                Console.WriteLine(("after: " + s));
            }
        }
    }
}
