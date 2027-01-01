#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Reads(Ring_Of_Runtime_Int32 ring)
    {
        Console.WriteLine(("ring holds " + MistText.Format(ring.__value_Snippet_Ring___Capacity)));
        Console.WriteLine(("its slots: " + MistText.Format(ring.Slots.Length)));
        if ((ring.__value_Snippet_Ring___Capacity == 4))
        {
            Ring_Of_Runtime_Int32 same = ring;
            Console.WriteLine(("a Ring<4>: " + MistText.Format(same.Size())));
        }
    }
    public static void Main()
    {
        Program.Reads(new Ring_Of_Runtime_Int32(4));
        Program.Reads(new Ring_Of_Runtime_Int32(9));
    }
}

#nullable enable annotations
namespace Snippet;
public class Ring_Of_Runtime_Int32
{
    public int[] Slots;
    internal int __value_Snippet_Ring___Capacity;
    public int Size()
    {
        return this.__value_Snippet_Ring___Capacity;
    }
    internal static int[] Initialize_Slots(int Capacity)
    {
        int[] t1 = new int[Capacity];
        return t1;
    }
    public Ring_Of_Runtime_Int32(int Capacity)
    {
        this.__value_Snippet_Ring___Capacity = Capacity;
        int[] t1 = Ring_Of_Runtime_Int32.Initialize_Slots(Capacity);
        this.Slots = t1;
    }
}
