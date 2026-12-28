#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Statics(int n)
    {
        Counter_Of_Runtime_Int32__Storage.ForClosing(1).value_hits = 5;
        Console.WriteLine(("Counter<2>.hits = " + MistText.Format(Counter_Of_Runtime_Int32__Storage.ForClosing(2).value_hits)));
        Console.WriteLine(("Counter<n>.hits = " + MistText.Format(Counter_Of_Runtime_Int32__Storage.ForClosing(n).value_hits)));
        int[] a = Counter_Of_Runtime_Int32__Storage.ForClosing(n).value_slots;
        Console.WriteLine(("Counter<n>.slots: length " + MistText.Format(a.Length)));
        int t12 = default(int);
        Console.WriteLine(("Twice(3) = " + MistText.Format(Counter_Of_Runtime_Int32.Twice(3, t12))));
    }
    public static void Main()
    {
        int t1 = ((int)1);
        Program.Statics(t1);
    }
}

#nullable enable annotations
namespace Snippet;
public class Counter_Of_Runtime_Int32
{
    internal int __value_Snippet_Counter___N;
    public static int Twice(int x, int N)
    {
        return (x * 2);
    }
    internal static int[] Initialize_slots(int N)
    {
        int[] t1 = new int[N];
        return t1;
    }
}
