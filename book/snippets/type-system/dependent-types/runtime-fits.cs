#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Fits(int n, int m)
    {
        int[] a = new int[n];
        int[] t1 = new int[m];
        a = t1;
        Console.WriteLine(("a: length " + MistText.Format(a.Length)));
        Cell_Of_Runtime_Int32 cell = new Cell_Of_Runtime_Int32(n);
        Console.WriteLine(("cell holds " + MistText.Format(cell.__value_Snippet_Cell___N)));
        if ((n == 15))
        {
            Cell_Of_Runtime_Int32 y = cell;
            Console.WriteLine(("as a Cell<15>: " + MistText.Format(y.Size())));
        }
    }
    public static void Main()
    {
        int t1 = ((int)15);
        int t2 = ((int)20);
        Program.Fits(t1, t2);
        int t3 = ((int)12);
        int t4 = ((int)20);
        Program.Fits(t3, t4);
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
