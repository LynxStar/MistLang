#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String value = new Union_Int32_String("Standard.Int32", ((object)42));
        Union_Int32_String t1 = value;
        System.Nullable<int> t2 = default(System.Nullable<int>);
        if ((t1.Payload is int))
        {
            t2 = new System.Nullable<int>(((int)t1.Payload));
        }
        System.Nullable<int> maybeInt = t2;
        int n = default(int);
        {
            System.Nullable<int> t6 = maybeInt;
            bool t7 = t6.HasValue;
            if (t7)
            {
                n = t6.Value;
                Console.WriteLine(("Got int: " + MistText.Format(n)));
            }
            else
            {
                Console.WriteLine("Not an int");
            }
        }
    }
}
