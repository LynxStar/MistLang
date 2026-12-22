using Standard;

namespace Snippet;

public interface ISized
{
    int __Fits(System.Func<int, bool> __admits);
    int __N(System.Func<int, bool> __admits);

    string Describe(int __N);
}

public class Both : ISized
{
    int ISized.__Fits(System.Func<int, bool> __admits) => (__admits(1) ? 1 : 0) + (__admits(2) ? 1 : 0);
    int ISized.__N(System.Func<int, bool> __admits) => __admits(1) ? 1 : 2;
    string ISized.Describe(int __N)
    {
        return this.Describe();
    }

    public string Describe()
    {
        return "both";
    }

    public Both()
    {
    }

    public static Both __CreateDefault()
    {
        return new Both();
    }
}

public class Program
{
    public static int Use(int __N, ISized s)
    {
        return __N;
    }

    public static void Main()
    {
        ISized two = new Both();
        ISized b = new Both();
        System.Console.WriteLine(System.FormattableString.Invariant($"two.N = {2}, b.N = {b.__N(__vN => __vN >= 2)}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"Use(b) = {Use(b.__N(__vN => __vN >= 2), b)}"));
        object o = new Both();
        {
            if ((o is ISized one && one.__Fits(__vN => __vN == 1) == 1))
            {
                System.Console.WriteLine(System.FormattableString.Invariant($"as ISized<1>: {1}"));
            }
        }
        bool fitsBoth = (o is ISized __e1 && __e1.__Fits(__vN => __vN >= 0) == 1);
        System.Console.WriteLine($"is ISized<ZeroOrPositiveInt>: {fitsBoth}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
