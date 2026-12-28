#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        object t1 = ((object)5);
        Console.WriteLine(MistText.Format(t1));
        object t2 = ((object)5);
        Console.WriteLine(MistText.Format(t2));
        object t3 = ((object)10);
        Console.WriteLine(MistText.Format(t3));
        object t4 = ((object)6);
        Console.WriteLine(MistText.Format(t4));
        object t5 = ((object)7);
        Console.WriteLine(MistText.Format(t5));
    }
}

#nullable enable annotations
namespace Snippet;
public class FixedBuffer_Of_Runtime_Int32
{
    internal int __value_Snippet_FixedBuffer___Size;
    public FixedBuffer_Of_Runtime_Int32(int Size)
    {
        this.__value_Snippet_FixedBuffer___Size = Size;
    }
}

#nullable enable annotations
namespace Snippet;
public class SmallBuffer : FixedBuffer_Of_Runtime_Int32
{
    public SmallBuffer() : base(10)
    {
    }
}
