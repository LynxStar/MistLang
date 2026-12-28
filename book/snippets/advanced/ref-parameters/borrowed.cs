#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void MutateBorrowed(Pair p)
    {
        p.SetX(999);
        Console.WriteLine(("mutated=" + p.Describe()));
    }
    public static void Main()
    {
        Pair p = new Pair(1, 2);
        Program.MutateBorrowed(p);
        Console.WriteLine(("owner after=" + p.Describe()));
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
