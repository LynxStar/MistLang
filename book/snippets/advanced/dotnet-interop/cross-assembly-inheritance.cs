#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.IO.MemoryStream memory = new System.IO.MemoryStream();
        System.IO.MemoryStream t1 = memory;
        byte t2 = unchecked((byte)65);
        t1.WriteByte(t2);
        System.IO.MemoryStream t3 = memory;
        byte t4 = unchecked((byte)66);
        t3.WriteByte(t4);
        System.IO.Stream stream = ((System.IO.Stream)memory);
        Console.WriteLine(("length=" + MistText.Format(stream.Length)));
        Console.WriteLine(("canRead=" + MistText.Format(stream.CanRead)));
    }
}
