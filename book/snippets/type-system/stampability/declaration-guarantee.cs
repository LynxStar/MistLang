#nullable enable annotations
using Console = System.Console;
namespace StampableGuarantee;
public class Program
{
    public static void Main(string[] args)
    {
        Point[] points = new Point[2];
        Box_Of_StampableGuarantee_Point[] boxes = new Box_Of_StampableGuarantee_Point[2];
        Console.WriteLine(("points[0].X=" + MistText.Format(points[0].X)));
        Console.WriteLine(("boxes[0].Item.Y=" + MistText.Format(boxes[0].Item.Y)));
    }
}

#nullable enable annotations
namespace StampableGuarantee;
public struct Point
{
    public int X;
    public int Y;
}

#nullable enable annotations
namespace StampableGuarantee;
public struct Box_Of_StampableGuarantee_Point
{
    public Point Item;
}
