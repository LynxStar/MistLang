using global::Standard;

namespace Snippet;

public class Widget
{
    public int Value;

    public Widget()
    {
        this.Value = 7;
    }

    public static Widget __CreateDefault()
    {
        return new Widget();
    }
}

public class Box<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T Value;

    public Box() : this(default(global::Mist.Emission.CSharp.__DefaultInit), () => default(T) ?? throw new global::System.InvalidOperationException("A semantic default witness is required when the CLR default is null."))
    {
    }

    public Box(global::System.Func<T> __default_T) : this(default(global::Mist.Emission.CSharp.__DefaultInit), __default_T)
    {
    }

    protected Box(global::Mist.Emission.CSharp.__DefaultInit marker, global::System.Func<T> __default_T)
    {
        this.Value = __default_T();
    }

    public static Box<T> __CreateDefault(global::System.Func<T> __default_T)
    {
        return new Box<T>(default(global::Mist.Emission.CSharp.__DefaultInit), __default_T);
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Box<global::Snippet.Widget> constructed = new global::Snippet.Box<global::Snippet.Widget>(() => global::Snippet.Widget.__CreateDefault());
        global::Snippet.Box<global::Snippet.Widget> defaulted = global::Snippet.Box<global::Snippet.Widget>.__CreateDefault(() => global::Snippet.Widget.__CreateDefault());
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"new={constructed.Value.Value} default={defaulted.Value.Value}"));
        constructed.Value.Value = 9;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"independent={defaulted.Value.Value}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
