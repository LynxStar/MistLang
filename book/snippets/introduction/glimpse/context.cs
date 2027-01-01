#nullable enable annotations
using Console = System.Console;
namespace Context;
public class Program
{
    public static string Route(string to)
    {
        Origin from = MistContext.slot0.Value;
        string t1 = ((string)from);
        string t2 = to;
        return ((t1 + " to ") + t2);
    }
    public static string Ticket()
    {
        return Program.Route("JFK");
    }
    public static void Main()
    {
        Origin london = ((Origin)"LHR");
        Origin paris = ((Origin)"CDG");
        {
            Origin installed = london;
            Origin t1 = MistContext.slot0.Value;
            MistContext.slot0.Value = installed;
            try
            {
                Console.WriteLine(Program.Ticket());
                {
                    Origin installed_1 = paris;
                    Origin t3 = MistContext.slot0.Value;
                    MistContext.slot0.Value = installed_1;
                    try
                    {
                        Console.WriteLine(Program.Ticket());
                    }
                    finally
                    {
                        MistContext.slot0.Value = t3;
                    }
                }
                Console.WriteLine(Program.Ticket());
            }
            finally
            {
                MistContext.slot0.Value = t1;
            }
        }
    }
}

#nullable enable annotations
namespace Context;
internal class Origin
{
    public readonly string Value;
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator string?(Origin? value)
    {
        if ((value is null))
        {
            return default(string);
        }
        return value.Value;
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Origin?(string? value)
    {
        if ((value is null))
        {
            return default(Origin);
        }
        return new Origin(value);
    }
    internal Origin(string value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}
