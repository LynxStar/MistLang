#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String value = new Union_Int32_String("Standard.Int32", ((object)42));
        int n = default(int);
        {
            Union_Int32_String t1 = value;
            bool t2 = (t1.Payload is int);
            if (t2)
            {
                n = ((int)t1.Payload);
                Console.WriteLine(("It's an int: " + MistText.Format(n)));
            }
        }
        string s = default(string);
        {
            Union_Int32_String t6 = value;
            bool t7 = (t6.Payload is string);
            if (t7)
            {
                s = ((string)t6.Payload);
                Console.WriteLine(("It's a string: " + s));
            }
        }
    }
}
