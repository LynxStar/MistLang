using global::Standard;
using global::System.IO;

namespace Snippets;

public class Program
{
    public static void Main()
    {
        {
            var ms = new global::System.IO.MemoryStream();
            global::MistContext.Push<global::System.IO.MemoryStream>(ms);
            try
            {
                ms.WriteByte(42);
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"length={ms.Length}"));
            }
            finally
            {
                global::MistContext.Pop<global::System.IO.MemoryStream>();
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
