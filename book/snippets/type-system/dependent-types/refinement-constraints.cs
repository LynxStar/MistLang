#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(MistText.Format(((object)new Snippet.SizedCollection_Of_Runtime_Int32(3).GetCount())));
        Snippet.FixedSlot_Of_Runtime_Int32 t4 = new Snippet.FixedSlot_Of_Runtime_Int32(1);
        Console.WriteLine(MistText.Format(((object)t4.GetCapacity())));
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public class SizedCollection_Of_Runtime_Int32
{
    internal int __value_Snippet_SizedCollection___Count;
    public int GetCount()
    {
        return this.__value_Snippet_SizedCollection___Count;
    }
    public SizedCollection_Of_Runtime_Int32(int Count)
    {
        this.__value_Snippet_SizedCollection___Count = Count;
    }
}

#nullable enable annotations
namespace Snippet;
public struct FixedSlot_Of_Runtime_Int32
{
    internal int __value_Snippet_FixedSlot___Capacity;
    public readonly int GetCapacity()
    {
        return this.__value_Snippet_FixedSlot___Capacity;
    }
    public FixedSlot_Of_Runtime_Int32(int Capacity)
    {
        this.__value_Snippet_FixedSlot___Capacity = Capacity;
    }
    public override string ToString()
    {
        return "Snippet.FixedSlot";
    }
}
