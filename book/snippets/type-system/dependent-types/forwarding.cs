#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        WideCounter_Of_Runtime_Int64 counter = ((WideCounter_Of_Runtime_Int64)new NarrowCounter_Of_Runtime_Int32(7));
        WideCounter_Of_Runtime_Int64 t2 = counter;
        long t3 = ((long)2);
        Console.WriteLine(MistText.Format(((object)t2.Remaining(t3))));
    }
}

#nullable enable annotations
namespace Snippet;
public class WideCounter_Of_Runtime_Int64
{
    internal long __value_Snippet_WideCounter___Limit;
    public long Remaining(long used)
    {
        return (this.__value_Snippet_WideCounter___Limit - used);
    }
    public WideCounter_Of_Runtime_Int64(long Limit)
    {
        this.__value_Snippet_WideCounter___Limit = Limit;
    }
}

#nullable enable annotations
namespace Snippet;
public class NarrowCounter_Of_Runtime_Int32 : WideCounter_Of_Runtime_Int64
{
    internal int __value_Snippet_NarrowCounter___Cap;
    public NarrowCounter_Of_Runtime_Int32(int Cap) : base(Cap)
    {
        this.__value_Snippet_NarrowCounter___Cap = Cap;
    }
}
