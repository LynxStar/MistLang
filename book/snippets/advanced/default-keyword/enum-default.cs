using Standard;

namespace Snippet;

public readonly struct Direction : System.IEquatable<Direction>
{
    private byte numberλ { get; init; }

    public static readonly Direction North = new Direction { numberλ = 0 };
    public static readonly Direction South = new Direction { numberλ = 1 };
    public static readonly Direction East = new Direction { numberλ = 2 };
    public static readonly Direction West = new Direction { numberλ = 3 };

    private static readonly string NorthλHeld = "N";
    private static readonly string SouthλHeld = "S";
    private static readonly string EastλHeld = "E";
    private static readonly string WestλHeld = "W";

    public string Value => numberλ switch
    {
        1 => Snippet.Direction.SouthλHeld,
        2 => Snippet.Direction.EastλHeld,
        3 => Snippet.Direction.WestλHeld,
        _ => Snippet.Direction.NorthλHeld,
    };

    public static implicit operator string(Direction e) => e.Value;

    public static explicit operator Direction?(string value)
    {
        if(Equals(value, Snippet.Direction.NorthλHeld)) return Snippet.Direction.North;
        if(Equals(value, Snippet.Direction.SouthλHeld)) return Snippet.Direction.South;
        if(Equals(value, Snippet.Direction.EastλHeld)) return Snippet.Direction.East;
        if(Equals(value, Snippet.Direction.WestλHeld)) return Snippet.Direction.West;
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
        2 => "East",
        3 => "West",
        _ => "North",
    };

    public static Direction __CreateDefault() => Snippet.Direction.North;
}

public class Program
{
    public static void Main(string[] args)
    {
        Snippet.Direction dir = Snippet.Direction.__CreateDefault();
        System.Console.WriteLine($"direction={dir}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
