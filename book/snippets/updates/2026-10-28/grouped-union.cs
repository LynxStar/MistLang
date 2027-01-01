#nullable enable annotations
using Console = System.Console;
namespace Updates;
public class Program
{
    public static void Main()
    {
        Union_Int32_String[] t1 = new Union_Int32_String[2];
        Union_Int32_String t2 = new Union_Int32_String("Standard.Int32", ((object)42));
        t1[0] = t2;
        Union_Int32_String t3 = new Union_Int32_String("Standard.String", ((object)"hello"));
        t1[1] = t3;
        Union_Int32_String[] values = t1;
        Union_Int32_String[] maybeValues = values;
        Console.WriteLine(MistText.Format(((object)values.Length)));
    }
}
