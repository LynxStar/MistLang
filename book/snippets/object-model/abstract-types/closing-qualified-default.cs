using global::Standard;

namespace Snippet;

public interface ISized<TN>
    where TN : IConstIntegral
{
    public static int N => ((int)TN.Value);

    int Size()
    {
        return ((int)TN.Value) * 10;
    }
}

public class Half : global::Snippet.ISized<Const_1>, global::Snippet.ISized<Const_2>
{
    public int __Size_Half0()
    {
        return 17;
    }

    int global::Snippet.ISized<Const_1>.Size() => this.__Size_Half0();

    public Half()
    {
    }

    public static Half __CreateDefault()
    {
        return new Half();
    }
}

public class Single : global::Snippet.ISized<Const_4>
{
    public int __Size_Single0()
    {
        return 41;
    }

    int global::Snippet.ISized<Const_4>.Size() => this.__Size_Single0();

    public Single()
    {
    }

    public static Single __CreateDefault()
    {
        return new Single();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Half half = new global::Snippet.Half();
        global::Snippet.ISized<Const_1> one = half;
        global::Snippet.ISized<Const_2> two = half;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"{one.Size()}, {two.Size()}"));
        global::Snippet.Single single = new global::Snippet.Single();
        global::System.Console.WriteLine(single.__Size_Single0().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
