#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Direction dir = Direction.North;
        Console.WriteLine(("direction=" + MistText.Format(dir)));
    }
}

#nullable enable annotations
using HashCode = System.HashCode;
namespace Snippet;
public readonly struct Direction
{
    internal readonly byte __position;
    public static readonly Direction North = new Direction(0, true);
    public static readonly Direction South = new Direction(1, true);
    public static readonly Direction East = new Direction(2, true);
    public static readonly Direction West = new Direction(3, true);
    private static readonly string __payload0 = Snippet.Direction.Initialize_North();
    private static readonly string __payload1 = Snippet.Direction.Initialize_South();
    private static readonly string __payload2 = Snippet.Direction.Initialize_East();
    private static readonly string __payload3 = Snippet.Direction.Initialize_West();
    internal static string Initialize_North()
    {
        return "N";
    }
    internal static string Initialize_South()
    {
        return "S";
    }
    internal static string Initialize_East()
    {
        return "E";
    }
    internal static string Initialize_West()
    {
        return "W";
    }
    private Direction(byte tag, bool __1)
    {
        this.__position = tag;
    }
    public string Value
    {
        get
        {
            if ((this.__position == 0))
            {
                return Snippet.Direction.__payload0;
            }
            if ((this.__position == 1))
            {
                return Snippet.Direction.__payload1;
            }
            if ((this.__position == 2))
            {
                return Snippet.Direction.__payload2;
            }
            if ((this.__position == 3))
            {
                return Snippet.Direction.__payload3;
            }
            throw new System.InvalidOperationException();
        }
    }
    public override string ToString()
    {
        if ((this.__position == 0))
        {
            return "North";
        }
        if ((this.__position == 1))
        {
            return "South";
        }
        if ((this.__position == 2))
        {
            return "East";
        }
        if ((this.__position == 3))
        {
            return "West";
        }
        throw new System.InvalidOperationException();
    }
    public override bool Equals(object other)
    {
        return ((other is Direction) && ((this.__position == ((Direction)other).__position) || object.Equals(this.Value, ((Direction)other).Value)));
    }
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Value);
    }
    public static implicit operator string(Direction member)
    {
        return member.Value;
    }
    [System.Text.Json.Serialization.JsonConstructor]
    public Direction(string value)
    {
        if (object.Equals(value, Snippet.Direction.__payload0))
        {
            this = Snippet.Direction.North;
            return;
        }
        if (object.Equals(value, Snippet.Direction.__payload1))
        {
            this = Snippet.Direction.South;
            return;
        }
        if (object.Equals(value, Snippet.Direction.__payload2))
        {
            this = Snippet.Direction.East;
            return;
        }
        if (object.Equals(value, Snippet.Direction.__payload3))
        {
            this = Snippet.Direction.West;
            return;
        }
        throw new System.Text.Json.JsonException();
    }
}
