#nullable enable annotations
using Console = System.Console;
namespace StampableConstraint;
public class Program
{
    private static int AllocationLength()
    {
        int[] items = new int[2];
        System.Span<int> buffer = stackalloc int[3];
        return (items.Length + buffer.Length);
    }
    private static int AllocationLength__1()
    {
        Point[] items = new Point[2];
        System.Span<Point> buffer = stackalloc Point[3];
        return (items.Length + buffer.Length);
    }
    private static int Forward()
    {
        return Program.AllocationLength();
    }
    private static int Forward__1()
    {
        return Program.AllocationLength__1();
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("int length=" + MistText.Format(Program.Forward())));
        Console.WriteLine(("point length=" + MistText.Format(Program.Forward__1())));
    }
}

#nullable enable annotations
namespace StampableConstraint;
public struct Point
{
    public int X;
    public int Y;
}
