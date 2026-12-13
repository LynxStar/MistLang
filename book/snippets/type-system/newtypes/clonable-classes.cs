using global::Standard;

namespace Snippet;

public class Tiger : global::Standard.IClonable<global::Snippet.Tiger>
{
    private static int made = 0;
    private int stripes;

    public Tiger(int stripes)
    {
        this.stripes = default(int);
        this.stripes = stripes;
    }

    public global::Snippet.Tiger Clone()
    {
        Tiger.made = Tiger.made + 1;
        return new global::Snippet.Tiger(this.stripes + Tiger.made);
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"stripes={this.stripes} made={Tiger.made}");
    }
}

internal class Jaguar : global::Standard.IClonable<global::Snippet.Jaguar>
{
    private static int made = 0;
    private int stripes;

    public Jaguar(int stripes)
    {
        this.stripes = default(int);
        this.stripes = stripes;
    }

    public global::Snippet.Jaguar Clone()
    {
        Jaguar.made = Jaguar.made + 1;
        return new global::Snippet.Jaguar(this.stripes + Jaguar.made);
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"stripes={this.stripes} made={Jaguar.made}");
    }

    public static explicit operator global::Snippet.Jaguar(global::Snippet.Tiger @this)
    {
        global::Snippet.Jaguar.made = global::Snippet.Jaguar.made + 1;
        return new global::Snippet.Jaguar(__In_Snippet_Tiger_stripes(@this) + global::Snippet.Jaguar.made);
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "stripes")]
    private static extern ref int __In_Snippet_Tiger_stripes(global::Snippet.Tiger __target);

    public static explicit operator global::Snippet.Tiger(global::Snippet.Jaguar @this)
    {
        __Out_Snippet_Tiger_made(null) = __Out_Snippet_Tiger_made(null) + 1;
        return new global::Snippet.Tiger(@this.stripes + __Out_Snippet_Tiger_made(null));
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.StaticField, Name = "made")]
    private static extern ref int __Out_Snippet_Tiger_made(global::Snippet.Tiger? __target);
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Tiger tiger = new global::Snippet.Tiger(10);
        global::Snippet.Jaguar first = ((global::Snippet.Jaguar)(tiger));
        global::Snippet.Jaguar second = ((global::Snippet.Jaguar)(tiger));
        global::Snippet.Tiger back = ((global::Snippet.Tiger)(second));
        global::Snippet.Jaguar kept = ((global::Snippet.Jaguar)(tiger));
        global::System.Console.WriteLine($"first {first.Describe()}");
        global::System.Console.WriteLine($"second {second.Describe()}");
        global::System.Console.WriteLine($"back {back.Describe()}");
        global::System.Console.WriteLine($"kept {kept.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
