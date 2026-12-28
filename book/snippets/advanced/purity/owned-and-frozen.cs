#nullable enable annotations
using Console = System.Console;
namespace PurityInputs;
public class Program
{
    public static int Seeded()
    {
        System.Collections.Generic.List<int> items = new System.Collections.Generic.List<int>();
        items.Add(1);
        items.Add(2);
        items.Add(3);
        return items.Count;
    }
    public static int Doubled(Gauge g)
    {
        return (g.Level * 2);
    }
    public static int Spent(Gauge g)
    {
        g.Raise();
        return g.Level;
    }
    public static int Shifted(Point p)
    {
        int t2 = (p.X + 10);
        p.X = t2;
        return (p.X + p.Y);
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("Seeded()=" + MistText.Format(Program.Seeded())));
        Gauge gauge = new Gauge(4);
        Console.WriteLine(("Doubled(gauge)=" + MistText.Format(Program.Doubled(gauge))));
        gauge.Raise();
        Console.WriteLine(("Doubled(gauge) after Raise=" + MistText.Format(Program.Doubled(gauge))));
        Console.WriteLine(("Spent(gauge)=" + MistText.Format(Program.Spent(gauge.Clone()))));
        Point p = new Point();
        p.X = 1;
        p.Y = 2;
        string t20 = MistText.Format(Program.Shifted(p));
        string t22 = MistText.Format(p.X);
        Console.WriteLine(((("Shifted(p)=" + t20) + " p.X=") + t22));
    }
}

#nullable enable annotations
namespace PurityInputs;
public struct Point
{
    public int X;
    public int Y;
}

#nullable enable annotations
namespace PurityInputs;
public class Gauge
{
    public int Level;
    public Gauge(int level)
    {
        this.Level = level;
    }
    public void Raise()
    {
        int t2 = (this.Level + 1);
        this.Level = t2;
    }
    public virtual Gauge Clone()
    {
        return ((Gauge)this.MemberwiseClone());
    }
}
