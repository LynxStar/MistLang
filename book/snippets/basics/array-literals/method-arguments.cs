#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void PrintAll(int[] items)
    {
        int[] t1 = items;
        int t2 = t1.Length;
        int index = 0;
        while ((index < t2))
        {
            int item = t1[index];
            Console.WriteLine(MistText.Format(((object)item)));
            index = (index + 1);
        }
    }
    public static void Main(string[] args)
    {
        int[] t1 = new int[3];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        Program.PrintAll(t1);
    }
}
