using Standard;
using System.IO;

namespace Snippets;

public class Program
{
    public static void Main()
    {
        {
            var ms = new MemoryStream();
            MistContext.Push<MemoryStream>(ms);
            try
            {
                ms.WriteByte(42);
                System.Console.WriteLine(System.FormattableString.Invariant($"length={ms.Length}"));
            }
            finally
            {
                MistContext.Pop<MemoryStream>();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
