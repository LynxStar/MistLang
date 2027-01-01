#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void Describe(Union_Int32_String value)
    {
        int n = default(int);
        {
            Union_Int32_String t1 = value;
            bool t2 = (t1.Payload is int);
            if (t2)
            {
                n = ((int)t1.Payload);
                Console.WriteLine(("  int: " + MistText.Format(n)));
            }
        }
        string s = default(string);
        {
            Union_Int32_String t6 = value;
            bool t7 = (t6.Payload is string);
            if (t7)
            {
                s = ((string)t6.Payload);
                Console.WriteLine(("  string: " + s));
            }
        }
    }
    private static Union_Int32_String GetValue(bool useInt)
    {
        if (useInt)
        {
            return new Union_Int32_String("Standard.Int32", ((object)100));
        }
        return new Union_Int32_String("Standard.String", ((object)"hello"));
    }
    public static void Main(string[] args)
    {
        Program.Describe(new Union_Int32_String("Standard.Int32", ((object)7)));
        Program.Describe(new Union_Int32_String("Standard.String", ((object)"Mist")));
        Union_Int32_String result = Program.GetValue(true);
        Console.WriteLine("GetValue(true) returned a value");
    }
}
