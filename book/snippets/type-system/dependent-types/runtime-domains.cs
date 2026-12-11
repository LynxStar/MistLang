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
    public readonly Snippet.Point __P;

    public int Sum()
    {
        return __P.X + __P.Y;
    }

    public Marker(Snippet.Point __P)
    {
        this.__P = __P;
    }

    public static Marker __CreateDefault(Snippet.Point __P)
    {
        return new Marker(__P);
    }
}

public class PointCounter
{
    public readonly Snippet.Point __P;

    public sealed class __Statics
    {
        public readonly Snippet.Point __P;
        public int hits;

        public __Statics(Snippet.Point __P)
        {
            this.__P = __P;
            __statics.Enter(new MistStatics.Value<Snippet.Point>(__P), this);
        }
    }

    private static readonly MistStatics.Table<MistStatics.Value<Snippet.Point>, __Statics> __statics = new MistStatics.Table<MistStatics.Value<Snippet.Point>, __Statics>(static key => new __Statics(key.Of));

    public static __Statics __StaticsOf(Snippet.Point __P)
    {
        return __statics.Of(new MistStatics.Value<Snippet.Point>(__P));
    }

    public PointCounter(Snippet.Point __P)
    {
        this.__P = __P;
    }

    public static PointCounter __CreateDefault(Snippet.Point __P)
    {
        return new PointCounter(__P);
    }
}

public class Program
{
    public static int Combine(Snippet.Point __P, Snippet.Marker a, Snippet.Marker b)
    {
        return a.Sum() + b.Sum();
    }

    public static void Domains(Snippet.Point p, Snippet.Point q, Snippet.Point r)
    {
        Snippet.Marker m = new Snippet.Marker(p);
        System.Console.WriteLine(System.FormattableString.Invariant($"m.Sum() = {m.Sum()}, m.P.X = {m.__P.X}"));
        Snippet.Marker n = new Snippet.Marker(p);
        System.Console.WriteLine(System.FormattableString.Invariant($"Combine(m, n) = {Combine(m.__P, m, n)}"));
        Snippet.Marker other = new Snippet.Marker(r);
        System.Console.WriteLine(System.FormattableString.Invariant($"other.Sum() = {other.Sum()}"));
        Snippet.PointCounter.__StaticsOf(p).hits = 5;
        System.Console.WriteLine(System.FormattableString.Invariant($"PointCounter<q>.hits = {Snippet.PointCounter.__StaticsOf(q).hits}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"PointCounter<r>.hits = {Snippet.PointCounter.__StaticsOf(r).hits}"));
    }

    public static void Main()
    {
        Domains(new Snippet.Point(1, 2), new Snippet.Point(1, 2), new Snippet.Point(3, 4));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
