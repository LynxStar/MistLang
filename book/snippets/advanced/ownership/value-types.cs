#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class ValueTypeDemo
{
    public static void AcceptReadonly(in Vec2 v)
    {
        Console.WriteLine(("readonly ref vec=" + v.Describe()));
    }
    public static void AcceptFrozen(Vec2 v)
    {
        Console.WriteLine(("frozen vec=" + v.Describe()));
    }
    public static void AcceptBorrowed(ref Vec2 v)
    {
        Console.WriteLine(("borrowed vec=" + v.Describe()));
    }
    public static void AcceptOwned(Vec2 v)
    {
        Console.WriteLine(("owned vec=" + v.Describe()));
    }
    public static void Main()
    {
        Vec2 v = new Vec2(3, 4);
        ValueTypeDemo.AcceptReadonly(in v);
        ValueTypeDemo.AcceptFrozen(v);
        ValueTypeDemo.AcceptBorrowed(ref v);
        ValueTypeDemo.AcceptOwned(v);
        Console.WriteLine(("original after all passes=" + v.Describe()));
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
    public readonly string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("Vec2(" + t2) + ", ") + t4) + ")");
    }
}
