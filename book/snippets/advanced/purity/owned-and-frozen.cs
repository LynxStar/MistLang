using global::Standard;

namespace PurityInputs;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Point
{
    public int X;
    public int Y;

    private Point(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public Point()
    {
        this.X = default(int);
        this.Y = default(int);
    }

    public static Point __CreateDefault()
    {
        return new Point();
    }
}

public class Gauge
{
    public int Level;

    public Gauge(int level)
    {
        this.Level = default(int);
        this.Level = level;
    }

    public void Raise()
    {
        this.Level = this.Level + 1;
    }
}

public class Program
{
    public static int Seeded()
    {
        global::System.Collections.Generic.List<int> items = new global::System.Collections.Generic.List<int>();
        items.Add(1);
        items.Add(2);
        items.Add(3);
        return items.Count;
    }

    public static int Doubled(global::PurityInputs.Gauge g)
    {
        return g.Level * 2;
    }

    public static int Spent(global::PurityInputs.Gauge g)
    {
        g.Raise();
        return g.Level;
    }

    public static int Shifted(global::PurityInputs.Point p)
    {
        p.X = p.X + 10;
        return p.X + p.Y;
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Seeded()={Seeded()}"));
        global::PurityInputs.Gauge gauge = new global::PurityInputs.Gauge(4);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Doubled(gauge)={Doubled(gauge)}"));
        gauge.Raise();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Doubled(gauge) after Raise={Doubled(gauge)}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Spent(gauge)={Spent(gauge)}"));
        global::PurityInputs.Point p = new global::PurityInputs.Point();
        p.X = 1;
        p.Y = 2;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Shifted(p)={Shifted(p)} p.X={p.X}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
