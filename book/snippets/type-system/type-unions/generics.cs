#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Box_Of_Union_Int32_Or_String box = new Box_Of_Union_Int32_Or_String(new Union_Int32_String("Standard.Int32", ((object)42)));
        Union_Int32_String ok = new Union_Int32_String("Standard.Int32", ((object)100));
        Union_Int32_String err = new Union_Int32_String("Standard.String", ((object)"not found"));
        int n = default(int);
        {
            Union_Int32_String t2 = ok;
            bool t3 = (t2.Payload is int);
            if (t3)
            {
                n = ((int)t2.Payload);
                Console.WriteLine(("ok: " + MistText.Format(n)));
            }
        }
        string s = default(string);
        {
            Union_Int32_String t7 = err;
            bool t8 = (t7.Payload is string);
            if (t8)
            {
                s = ((string)t7.Payload);
                Console.WriteLine(("err: " + s));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
internal class Box_Of_Union_Int32_Or_String
{
    public Union_Int32_String Value;
    public Box_Of_Union_Int32_Or_String(Union_Int32_String value)
    {
        this.Value = value;
    }
}
