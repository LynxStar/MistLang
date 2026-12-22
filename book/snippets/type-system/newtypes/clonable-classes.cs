using Standard;

namespace Snippet;

public class Tiger : IClonable<Tiger>
{
    private static int made = 0;
    private int stripes;

    public Tiger(int stripes)
    {
        this.stripes = default(int);
        this.stripes = stripes;
    }

    public Tiger Clone()
    {
        Tiger.made = Tiger.made + 1;
        return new Tiger(this.stripes + Tiger.made);
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"stripes={this.stripes} made={Tiger.made}");
    }
}

internal class Jaguar : IClonable<Jaguar>
{
    private static int made = 0;
    private int stripes;

    public Jaguar(int stripes)
    {
        this.stripes = default(int);
        this.stripes = stripes;
    }

    public Jaguar Clone()
    {
        Jaguar.made = Jaguar.made + 1;
        return new Jaguar(this.stripes + Jaguar.made);
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"stripes={this.stripes} made={Jaguar.made}");
    }

    public static explicit operator Jaguar(Tiger @this)
    {
        Jaguar.made = Jaguar.made + 1;
        return new Jaguar(__In_Snippet_Tiger_stripes(@this) + Jaguar.made);
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "stripes")]
    private static extern ref int __In_Snippet_Tiger_stripes(Tiger __target);

    public static explicit operator Tiger(Jaguar @this)
    {
        __Out_Snippet_Tiger_made(null) = __Out_Snippet_Tiger_made(null) + 1;
        return new Tiger(@this.stripes + __Out_Snippet_Tiger_made(null));
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.StaticField, Name = "made")]
    private static extern ref int __Out_Snippet_Tiger_made(Tiger? __target);
}

public class Program
{
    public static void Main(string[] args)
    {
        Tiger tiger = new Tiger(10);
        Jaguar first = ((Jaguar)(tiger));
        Jaguar second = ((Jaguar)(tiger));
        Tiger back = ((Tiger)(second));
        Jaguar kept = ((Jaguar)(tiger));
        System.Console.WriteLine($"first {first.Describe()}");
        System.Console.WriteLine($"second {second.Describe()}");
        System.Console.WriteLine($"back {back.Describe()}");
        System.Console.WriteLine($"kept {kept.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
