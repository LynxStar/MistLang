#nullable enable annotations
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Union_Int32_String a = new Union_Int32_String("Standard.Int32", ((object)42));
        Union_Int32_String b = new Union_Int32_String("Standard.String", ((object)"hello"));
        a = b;
        b = a;
    }
}
