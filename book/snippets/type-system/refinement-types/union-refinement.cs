using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        Union_Byte_Int32 childAge = (Union_Byte_Int32)((int)5);
        Union_Byte_Int32 byteVal = (Union_Byte_Int32)((byte)50);
        System.Console.WriteLine($"childAge = {childAge}");
        System.Console.WriteLine($"byteVal = {byteVal}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
