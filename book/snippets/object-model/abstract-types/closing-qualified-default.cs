using Standard;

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

public class Half : ISized<Const_1>, ISized<Const_2>
{
    public int __Size_Half0()
    {
        return 17;
    }

    int ISized<Const_1>.Size() => this.__Size_Half0();

    public Half()
    {
    }

    public static Half __CreateDefault()
    {
        return new Half();
    }
}

public class Single : ISized<Const_4>
{
    public int __Size_Single0()
    {
        return 41;
    }

    int ISized<Const_4>.Size() => this.__Size_Single0();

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
        Half half = new Half();
        ISized<Const_1> one = half;
        ISized<Const_2> two = half;
        System.Console.WriteLine(System.FormattableString.Invariant($"{one.Size()}, {two.Size()}"));
        Single single = new Single();
        System.Console.WriteLine(single.__Size_Single0().ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
