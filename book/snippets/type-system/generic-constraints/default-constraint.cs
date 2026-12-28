#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Box_Of_Int32 numbers = new Box_Of_Int32();
        Box_Of_String text = new Box_Of_String();
        Box_Of_Snippet_Direction directions = new Box_Of_Snippet_Direction();
        Box_Of_Snippet_Widget widgets = new Box_Of_Snippet_Widget();
        string t3 = MistText.Format(numbers.Get());
        string t5 = text.Get();
        string t8 = MistText.Format(directions.Get());
        Console.WriteLine(((((("number=" + t3) + " text='") + t5) + "' direction=") + t8));
        Widget first = widgets.Get();
        first.Value = 9;
        Console.WriteLine(("fresh=" + MistText.Format(widgets.Get().Value)));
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
    private static readonly string __payload0 = Snippet.Direction.Initialize_North();
    private static readonly string __payload1 = Snippet.Direction.Initialize_South();
    internal static string Initialize_North()
    {
        return "N";
    }
    internal static string Initialize_South()
    {
        return "S";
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
        throw new System.Text.Json.JsonException();
    }
}

#nullable enable annotations
namespace Snippet;
public class Widget
{
    public int Value;
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_Int32
{
    public int Get()
    {
        int t1 = default(int);
        return t1;
    }
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_String
{
    public string Get()
    {
        return "";
    }
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_Snippet_Direction
{
    public Direction Get()
    {
        return Direction.North;
    }
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_Snippet_Widget
{
    public Widget Get()
    {
        Widget t1 = new Widget();
        t1.Value = 7;
        return t1;
    }
}
