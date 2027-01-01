#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String value = new Union_Int32_String("Standard.Int32", ((object)42));
        Union_Boolean_Int32_String widened = new Union_Boolean_Int32_String(value.Tag, value.Payload);
        int n = default(int);
        {
            Union_Boolean_Int32_String t1 = widened;
            bool t2 = (t1.Payload is int);
            if (t2)
            {
                n = ((int)t1.Payload);
                Console.WriteLine(("widened int: " + MistText.Format(n)));
            }
        }
    }
}
