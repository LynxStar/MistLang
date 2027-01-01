#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        System.IO.MemoryStream ms = new System.IO.MemoryStream();
        System.IO.MemoryStream t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = ms;
        try
        {
            System.IO.MemoryStream t2 = ms;
            byte t3 = unchecked((byte)42);
            t2.WriteByte(t3);
            Console.WriteLine(("length=" + MistText.Format(ms.Length)));
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}
