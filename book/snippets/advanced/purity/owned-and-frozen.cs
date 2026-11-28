using Standard;

namespace PurityInputs;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Point
{
    public int X;
    public int Y;

    private Point(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(Mist.Emission.CSharp.__StructInit));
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

public class Gauge : Standard.IClonable<PurityInputs.Gauge>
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

    public PurityInputs.Gauge Clone()
    {
        var copy = (PurityInputs.Gauge)MemberwiseClone();
        return copy;
    }
}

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

    public static int Doubled(PurityInputs.Gauge g)
    {
        return g.Level * 2;
    }

    public static int Spent(PurityInputs.Gauge g)
    {
        g.Raise();
        return g.Level;
    }

    public static int Shifted(PurityInputs.Point p)
    {
        p.X = p.X + 10;
        return p.X + p.Y;
    }

    public static void Main(string[] args)
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"Seeded()={Seeded()}"));
        PurityInputs.Gauge gauge = new PurityInputs.Gauge(4);
        System.Console.WriteLine(System.FormattableString.Invariant($"Doubled(gauge)={Doubled(gauge)}"));
        gauge.Raise();
        System.Console.WriteLine(System.FormattableString.Invariant($"Doubled(gauge) after Raise={Doubled(gauge)}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"Spent(gauge)={Spent(gauge)}"));
        PurityInputs.Point p = new PurityInputs.Point();
        p.X = 1;
        p.Y = 2;
        System.Console.WriteLine(System.FormattableString.Invariant($"Shifted(p)={Shifted(p)} p.X={p.X}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
