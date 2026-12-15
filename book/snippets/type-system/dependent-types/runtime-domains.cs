using Standard;

namespace Snippet;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct Point
{
    public readonly int X;
    public readonly int Y;

    public Point(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    private Point(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(Mist.Emission.CSharp.__StructInit));
    }
}

public class Marker
{
    public readonly Point __P;

    public int Sum()
    {
        return __P.X + __P.Y;
    }

    public Marker(Point __P)
    {
        this.__P = __P;
    }

    public static Marker __CreateDefault(Point __P)
    {
        return new Marker(__P);
    }
}

public class PointCounter
{
    public readonly Point __P;

    public sealed class __Statics
    {
        public readonly Point __P;
        public int hits;

        public __Statics(Point __P)
        {
            this.__P = __P;
            __statics.Enter(new MistStatics.Value<Point>(__P), this);
        }
    }

    private static readonly MistStatics.Table<MistStatics.Value<Point>, __Statics> __statics = new MistStatics.Table<MistStatics.Value<Point>, __Statics>(static key => new __Statics(key.Of));

    public static __Statics __StaticsOf(Point __P)
    {
        return __statics.Of(new MistStatics.Value<Point>(__P));
    }

    public PointCounter(Point __P)
    {
        this.__P = __P;
    }

    public static PointCounter __CreateDefault(Point __P)
    {
        return new PointCounter(__P);
    }
}

public class Program
{
    public static int Combine(Point __P, Marker a, Marker b)
    {
        return a.Sum() + b.Sum();
    }

    public static void Domains(Point p, Point q, Point r)
    {
        Marker m = new Marker(p);
        System.Console.WriteLine(System.FormattableString.Invariant($"m.Sum() = {m.Sum()}, m.P.X = {m.__P.X}"));
        Marker n = new Marker(p);
        System.Console.WriteLine(System.FormattableString.Invariant($"Combine(m, n) = {Combine(m.__P, m, n)}"));
        Marker other = new Marker(r);
        System.Console.WriteLine(System.FormattableString.Invariant($"other.Sum() = {other.Sum()}"));
        PointCounter.__StaticsOf(p).hits = 5;
        System.Console.WriteLine(System.FormattableString.Invariant($"PointCounter<q>.hits = {PointCounter.__StaticsOf(q).hits}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"PointCounter<r>.hits = {PointCounter.__StaticsOf(r).hits}"));
    }

    public static void Main()
    {
        Domains(new Point(1, 2), new Point(1, 2), new Point(3, 4));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
