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

internal class Creator<T>
    where T : new()
{
    private readonly global::System.Func<T> __construct_T_0;

    public T Create()
    {
        return __construct_T_0();
    }

    public Creator() : this(default(global::Mist.Emission.CSharp.__DefaultInit), () => new T())
    {
    }

    public Creator(global::System.Func<T> __construct_T_0) : this(default(global::Mist.Emission.CSharp.__DefaultInit), __construct_T_0)
    {
    }

    protected Creator(global::Mist.Emission.CSharp.__DefaultInit marker, global::System.Func<T> __construct_T_0)
    {
        this.__construct_T_0 = __construct_T_0;
    }

    public static Creator<T> __CreateDefault(global::System.Func<T> __construct_T_0)
    {
        return new Creator<T>(default(global::Mist.Emission.CSharp.__DefaultInit), __construct_T_0);
    }
}

internal class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Creator<global::Snippet.Box<global::Snippet.Widget>> creator = new global::Snippet.Creator<global::Snippet.Box<global::Snippet.Widget>>(() => new global::Snippet.Box<global::Snippet.Widget>(() => global::Snippet.Widget.__CreateDefault()));
        global::Snippet.Box<global::Snippet.Widget> box = creator.Create();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"value={box.Value.Value}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
