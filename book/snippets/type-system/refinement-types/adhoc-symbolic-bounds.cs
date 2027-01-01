#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Buffer_Of_Runtime_Int32 t1 = new Buffer_Of_Runtime_Int32(4);
        int t2 = ((int)3);
        Console.WriteLine(MistText.Format(((object)t1.At(t2))));
        Tally t5 = new Tally();
        int t6 = ((int)2);
        Console.WriteLine(MistText.Format(((object)TallyExtensions_adhocsymbolicbounds_0.Pick(t5, t6))));
        int t9 = ((int)2);
        Console.WriteLine(MistText.Format(((object)Ranges.Width(t9, 5))));
    }
}

#nullable enable annotations
namespace Snippet;
public class Tally
{
    public int Count
    {
        get
        {
            return 3;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Ranges
{
    public static int Width(int lo, int hi)
    {
        return (hi - lo);
    }
}

#nullable enable annotations
namespace Snippet;
public class Buffer_Of_Runtime_Int32
{
    internal int __value_Snippet_Buffer___Size;
    public int At(int index)
    {
        return index;
    }
    public Buffer_Of_Runtime_Int32(int Size)
    {
        this.__value_Snippet_Buffer___Size = Size;
    }
}
