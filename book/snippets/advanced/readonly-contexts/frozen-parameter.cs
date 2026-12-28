#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class FrozenDemo
{
    public static void FreezeAndRead(Pair p)
    {
        int sum = p.Sum();
        Console.WriteLine(("frozen sum=" + MistText.Format(sum)));
    }
    public static void Main(string[] args)
    {
        Pair p = new Pair(5, 10);
        FrozenDemo.FreezeAndRead(p);
        p.SetX(50);
        Console.WriteLine(("after thaw=" + p.Describe()));
    }
}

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
    public int Sum()
    {
        return (this.X + this.Y);
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("Pair(" + t2) + ", ") + t4) + ")");
    }
    public void SetX(int x)
    {
        this.X = x;
    }
}
