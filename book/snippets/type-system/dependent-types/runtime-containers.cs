#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Boundary(int x)
    {
        int t1 = x;
        System.Collections.Generic.List<Cell_Of_Runtime_Int32> cells = new System.Collections.Generic.List<Cell_Of_Runtime_Int32>();
        cells.Add(new Cell_Of_Runtime_Int32(x));
        if ((cells.Count > 0))
        {
            int t7 = x;
            System.Collections.Generic.List<Cell_Of_Runtime_Int32> t8 = cells;
            int t9 = ((int)0);
            Cell_Of_Runtime_Int32 first = t8[t9];
            Console.WriteLine(("cell from a List: " + MistText.Format(first.Size())));
        }
        int t13 = x;
        System.Collections.Generic.List<Ring_Of_Runtime_Int32> rings = new System.Collections.Generic.List<Ring_Of_Runtime_Int32>();
        rings.Add(new Ring_Of_Runtime_Int32(x));
        Ring_Of_Runtime_Int32 r = default(Ring_Of_Runtime_Int32);
        {
            bool t17;
            if ((rings.Count > 0))
            {
                System.Collections.Generic.List<Ring_Of_Runtime_Int32> t20 = rings;
                int t21 = ((int)0);
                Ring_Of_Runtime_Int32 t22 = t20[t21];
                int t23 = x;
                r = t22;
                t17 = true;
            }
            else
            {
                t17 = false;
            }
            if (t17)
            {
                Console.WriteLine(("ring from a List: " + MistText.Format(r.__value_Snippet_Ring___Capacity)));
            }
        }
        int t27 = x;
        Cell_Of_Runtime_Int32[] t28 = new Cell_Of_Runtime_Int32[2];
        int t29 = t28.Length;
        int index = 0;
        while ((index < t29))
        {
            Cell_Of_Runtime_Int32 t31 = new Cell_Of_Runtime_Int32(t27);
            t28[index] = t31;
            index = (index + 1);
        }
        Cell_Of_Runtime_Int32[] stamped = t28;
        Console.WriteLine(("stamped: " + MistText.Format(stamped[1].Size())));
    }
    public static void Main()
    {
        int t1 = ((int)15);
        Program.Boundary(t1);
    }
}

#nullable enable annotations
namespace Snippet;
public struct Cell_Of_Runtime_Int32
{
    internal int __value_Snippet_Cell___N;
    public readonly int Size()
    {
        return this.__value_Snippet_Cell___N;
    }
    public Cell_Of_Runtime_Int32(int N)
    {
        this.__value_Snippet_Cell___N = N;
    }
    public override string ToString()
    {
        return "Snippet.Cell";
    }
}

#nullable enable annotations
namespace Snippet;
public class Ring_Of_Runtime_Int32
{
    internal int __value_Snippet_Ring___Capacity;
    public Ring_Of_Runtime_Int32(int Capacity)
    {
        this.__value_Snippet_Ring___Capacity = Capacity;
    }
}
