using Standard;

namespace Snippet;

public readonly struct Direction : System.IEquatable<Direction>
{
    private byte numberλ { get; init; }

    public static readonly Direction North = new Direction { numberλ = 0 };
    public static readonly Direction South = new Direction { numberλ = 1 };

    private static readonly string NorthλHeld = "N";
    private static readonly string SouthλHeld = "S";

    public string Value => numberλ switch
    {
        1 => Snippet.Direction.SouthλHeld,
        _ => Snippet.Direction.NorthλHeld,
    };

    public static implicit operator string(Direction e) => e.Value;

    public static explicit operator Direction?(string value)
    {
        if(Equals(value, Snippet.Direction.NorthλHeld)) return Snippet.Direction.North;
        if(Equals(value, Snippet.Direction.SouthλHeld)) return Snippet.Direction.South;
        return null;
    }

    [System.Text.Json.Serialization.JsonConstructor]
    public Direction(string value) => this = (Direction?)value ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'Direction'.");

    public bool Equals(Direction other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is Direction variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(Direction left, Direction right) => left.Equals(right);

    public static bool operator !=(Direction left, Direction right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "South",
        _ => "North",
    };

    public static Direction __CreateDefault() => Snippet.Direction.North;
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
    private readonly System.Func<T> __default_T;

    public T Get()
    {
        return __default_T();
    }

    public Box() : this(default(Mist.Emission.CSharp.__DefaultInit), () => default(T) ?? throw new System.InvalidOperationException("A semantic default witness is required when the CLR default is null."))
    {
    }

    public Box(System.Func<T> __default_T) : this(default(Mist.Emission.CSharp.__DefaultInit), __default_T)
    {
    }

    protected Box(Mist.Emission.CSharp.__DefaultInit marker, System.Func<T> __default_T)
    {
        this.__default_T = __default_T;
    }

    public static Box<T> __CreateDefault(System.Func<T> __default_T)
    {
        return new Box<T>(default(Mist.Emission.CSharp.__DefaultInit), __default_T);
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        Box<int> numbers = new Box<int>(() => default(int));
        Box<string> text = new Box<string>(() => "");
        Box<Snippet.Direction> directions = new Box<Snippet.Direction>(() => Snippet.Direction.__CreateDefault());
        Box<Widget> widgets = new Box<Widget>(() => Widget.__CreateDefault());
        System.Console.WriteLine(System.FormattableString.Invariant($"number={numbers.Get()} text='{text.Get()}' direction={directions.Get()}"));
        Widget first = widgets.Get();
        first.Value = 9;
        System.Console.WriteLine(System.FormattableString.Invariant($"fresh={widgets.Get().Value}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
