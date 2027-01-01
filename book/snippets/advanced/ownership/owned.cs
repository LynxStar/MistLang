#nullable enable annotations
namespace Snippet;
public class Pair
{
    public int X;
    public int Y;
    public Pair(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    public void SetX(int x)
    {
        this.X = x;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("Pair(" + t2) + ", ") + t4) + ")");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class OwnedDemo
{
    public static void Run()
    {
        Pair p = new Pair(3, 7);
        p.SetX(100);
        Console.WriteLine(("owned pair=" + p.Describe()));
    }
}
