#nullable enable annotations
namespace Snippet;
public class Program
{
    public static Union_Int32_String Parse(string input)
    {
        if ((input == "42"))
        {
            return new Union_Int32_String("Standard.Int32", ((object)42));
        }
        return new Union_Int32_String("Standard.String", ((object)input));
    }
    public static void Main(string[] args)
    {
        Union_Int32_String a = new Union_Int32_String("Standard.Int32", ((object)100));
        Union_Int32_String b = new Union_Int32_String("Standard.String", ((object)"hello"));
        Union_Int32_String c = Program.Parse("42");
    }
}
