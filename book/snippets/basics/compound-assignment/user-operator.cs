#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Vec2 position = new Vec2(1, 2);
        position = (position + new Vec2(10, 20));
        string t5 = MistText.Format(position.X);
        string t7 = MistText.Format(position.Y);
        Console.WriteLine(((("position is " + t5) + ", ") + t7));
    }
}

#nullable enable annotations
namespace Snippet;
public struct Vec2
{
    public int X;
    public int Y;
    public Vec2(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    public static Vec2 operator +(Vec2 a, Vec2 b)
    {
        return new Vec2((a.X + b.X), (a.Y + b.Y));
    }
}
