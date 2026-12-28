#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] counts = new int[4];
        Console.WriteLine(("counts[0]=" + MistText.Format(counts[0])));
        Vector2[] positions = new Vector2[3];
        Console.WriteLine(("positions[0].X=" + MistText.Format(positions[0].X)));
        Console.WriteLine(("positions[1].Y=" + MistText.Format(positions[1].Y)));
    }
}

#nullable enable annotations
namespace Snippet;
public struct Vector2
{
    public int X;
    public int Y;
}
