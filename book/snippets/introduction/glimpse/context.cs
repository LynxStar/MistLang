using Standard;

namespace Context;

#pragma warning disable CS0660, CS0661
internal class Origin : IClonable<Origin>
{
    public readonly string Value;

    public Origin(string value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString();

    public int Length => Value.Length;

    public char this[int index]
        => Value[index];

    public Origin Clone()
        => new Origin(Value);

    public Origin Substring(int startIndex)
        => new Origin(Value.Substring(startIndex));

    public bool Contains(Origin value)
        => Value.Contains(value.Value);

    public Origin ToUpper()
        => new Origin(Value.ToUpperInvariant());

    public char[] ToCharArray()
        => Value.ToCharArray();

    public static implicit operator string(Origin value)
        => value is null ? null! : value.Value;

    public static explicit operator Origin(string value)
        => new Origin(value);

    public static Origin operator +(Origin a, Origin b)
        => new Origin((a.Value + b.Value));

    public static bool operator ==(Origin a, Origin b)
        => (a.Value == b.Value);

    public static bool operator !=(Origin a, Origin b)
        => (a.Value != b.Value);
}
#pragma warning restore CS0660, CS0661

public class Program
{
    public static string Route(string to)
    {
        var from = (Origin)MistContext.Peek<Origin>();
        return $"{from} to {to}";
    }

    public static string Ticket()
    {
        return Route("JFK");
    }

    public static void Main()
    {
        Origin london = ((Origin)("LHR"));
        Origin paris = ((Origin)("CDG"));
        {
            var __e1 = london;
            MistContext.Push<Origin>(__e1);
            try
            {
                System.Console.WriteLine(Ticket());
                {
                    var __e2 = paris;
                    MistContext.Push<Origin>(__e2);
                    try
                    {
                        System.Console.WriteLine(Ticket());
                    }
                    finally
                    {
                        MistContext.Pop<Origin>();
                    }
                }
                System.Console.WriteLine(Ticket());
            }
            finally
            {
                MistContext.Pop<Origin>();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
