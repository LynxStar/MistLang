using Standard;

namespace Snippet;

public class Counter
{
    public readonly int __N;

    public sealed class __Statics
    {
        public readonly int __N;
        public int hits;
        public int[] slots;

        public __Statics(int __N)
        {
            this.__N = __N;
            __statics.Enter(__N, this);
            this.slots = new int[__N];
        }
    }

    private static readonly MistStatics.Table<int, __Statics> __statics = new MistStatics.Table<int, __Statics>(static key => new __Statics(key));

    public static __Statics __StaticsOf(int __N)
    {
        return __statics.Of(__N);
    }

    public static int Twice(int __N, int x)
    {
        return x * 2;
    }

    public Counter(int __N)
    {
        this.__N = __N;
    }

    public static Counter __CreateDefault(int __N)
    {
        return new Counter(__N);
    }
}

public class Program
{
    public static void Statics(int n)
    {
        Snippet.Counter.__StaticsOf(1).hits = 5;
        System.Console.WriteLine(System.FormattableString.Invariant($"Counter<2>.hits = {Snippet.Counter.__StaticsOf(2).hits}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"Counter<n>.hits = {Snippet.Counter.__StaticsOf(n).hits}"));
        int[] a = Snippet.Counter.__StaticsOf(n).slots;
        System.Console.WriteLine(System.FormattableString.Invariant($"Counter<n>.slots: length {a.Length}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"Twice(3) = {Snippet.Counter.Twice(default, 3)}"));
    }

    public static void Main()
    {
        Statics(1);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
