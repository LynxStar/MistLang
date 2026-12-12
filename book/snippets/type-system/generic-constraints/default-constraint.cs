using global::Standard;

namespace Snippet;

public sealed record class Direction(string Value)
{
    public static readonly Direction North = new Direction("N");
    public static readonly Direction South = new Direction("S");

    public static implicit operator string(Direction e) => e.Value;

    public static explicit operator Direction?(string value)
    {
        if(Equals(value, global::Snippet.Direction.North.Value)) return global::Snippet.Direction.North;
        if(Equals(value, global::Snippet.Direction.South.Value)) return global::Snippet.Direction.South;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.Direction.North)) return "North";
        if(ReferenceEquals(this, global::Snippet.Direction.South)) return "South";
        return Value.ToString()!;
    }

    public static Direction __CreateDefault() => global::Snippet.Direction.North;
}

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
    private readonly global::System.Func<T> __default_T;

    public T Get()
    {
        return __default_T();
    }

    public Box() : this(default(global::Mist.Emission.CSharp.__DefaultInit), () => default(T) ?? throw new global::System.InvalidOperationException("A semantic default witness is required when the CLR default is null."))
    {
    }

    public Box(global::System.Func<T> __default_T) : this(default(global::Mist.Emission.CSharp.__DefaultInit), __default_T)
    {
    }

    protected Box(global::Mist.Emission.CSharp.__DefaultInit marker, global::System.Func<T> __default_T)
    {
        this.__default_T = __default_T;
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
        global::Snippet.Box<int> numbers = new global::Snippet.Box<int>(() => default(int));
        global::Snippet.Box<string> text = new global::Snippet.Box<string>(() => "");
        global::Snippet.Box<global::Snippet.Direction> directions = new global::Snippet.Box<global::Snippet.Direction>(() => global::Snippet.Direction.__CreateDefault());
        global::Snippet.Box<global::Snippet.Widget> widgets = new global::Snippet.Box<global::Snippet.Widget>(() => global::Snippet.Widget.__CreateDefault());
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"number={numbers.Get()} text='{text.Get()}' direction={directions.Get()}"));
        global::Snippet.Widget first = widgets.Get();
        first.Value = 9;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"fresh={widgets.Get().Value}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
