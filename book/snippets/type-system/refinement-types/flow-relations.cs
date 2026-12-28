#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Reserve(int needed, int available)
    {
        string t1 = MistText.Format(needed);
        string t2 = MistText.Format(available);
        Console.WriteLine(((("Reserved " + t1) + " of ") + t2));
    }
    public static void Demo(int used, int capacity)
    {
        if ((used <= capacity))
        {
            int doubled = (capacity * 2);
            Program.Reserve(used, doubled);
        }
    }
    public static void Main(string[] args)
    {
        int t1 = ((int)4);
        Program.Demo(3, t1);
    }
}
