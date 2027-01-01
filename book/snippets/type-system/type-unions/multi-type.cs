#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void DescribeTriple(Union_Boolean_Int32_String value)
    {
        int n = default(int);
        {
            Union_Boolean_Int32_String t1 = value;
            bool t2 = (t1.Payload is int);
            if (t2)
            {
                n = ((int)t1.Payload);
                Console.WriteLine(("  int: " + MistText.Format(n)));
            }
        }
        string s = default(string);
        {
            Union_Boolean_Int32_String t6 = value;
            bool t7 = (t6.Payload is string);
            if (t7)
            {
                s = ((string)t6.Payload);
                Console.WriteLine(("  string: " + s));
            }
        }
        bool b = default(bool);
        {
            Union_Boolean_Int32_String t11 = value;
            bool t12 = (t11.Payload is bool);
            if (t12)
            {
                b = ((bool)t11.Payload);
                Console.WriteLine(("  bool: " + MistText.Format(b)));
            }
        }
    }
    public static void Main(string[] args)
    {
        Union_Boolean_Int32_String tri1 = new Union_Boolean_Int32_String("Standard.Int32", ((object)99));
        Union_Boolean_Int32_String tri2 = new Union_Boolean_Int32_String("Standard.String", ((object)"triple"));
        Union_Boolean_Int32_String tri3 = new Union_Boolean_Int32_String("Standard.Boolean", ((object)true));
        Program.DescribeTriple(tri1);
        Program.DescribeTriple(tri2);
        Program.DescribeTriple(tri3);
    }
}
