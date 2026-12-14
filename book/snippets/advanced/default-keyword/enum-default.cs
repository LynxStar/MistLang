using global::Standard;

namespace Snippet;

public sealed record class Direction(string Value)
{
    public static readonly Direction North = new Direction("N");
    public static readonly Direction South = new Direction("S");
    public static readonly Direction East = new Direction("E");
    public static readonly Direction West = new Direction("W");

    public static implicit operator string(Direction e) => e.Value;

    public static explicit operator Direction?(string value)
    {
        if(Equals(value, global::Snippet.Direction.North.Value)) return global::Snippet.Direction.North;
        if(Equals(value, global::Snippet.Direction.South.Value)) return global::Snippet.Direction.South;
        if(Equals(value, global::Snippet.Direction.East.Value)) return global::Snippet.Direction.East;
        if(Equals(value, global::Snippet.Direction.West.Value)) return global::Snippet.Direction.West;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.Direction.North)) return "North";
        if(ReferenceEquals(this, global::Snippet.Direction.South)) return "South";
        if(ReferenceEquals(this, global::Snippet.Direction.East)) return "East";
        if(ReferenceEquals(this, global::Snippet.Direction.West)) return "West";
        return Value.ToString()!;
    }

    public static Direction __CreateDefault() => global::Snippet.Direction.North;
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Direction dir = global::Snippet.Direction.__CreateDefault();
        global::System.Console.WriteLine($"direction={dir}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
