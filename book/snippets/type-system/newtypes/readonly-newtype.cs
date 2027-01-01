#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Reading live = new Reading(20, "C");
        live.Value = 21;
        Recorded recorded = new Recorded(19, "C");
        string t3 = live.Describe();
        string t5 = recorded.Describe();
        Console.WriteLine(((("live=" + t3) + " recorded=") + t5));
    }
}

#nullable enable annotations
namespace Snippet;
public class Reading
{
    public int Value;
    public string Unit;
    public Reading(int value, string unit)
    {
        this.Value = value;
        this.Unit = unit;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.Value);
        string t3 = this.Unit;
        return ((t2 + " ") + t3);
    }
    internal Reading(System.ValueTuple arg0, int arg1, string arg2)
    {
        this.Value = arg1;
        this.Unit = arg2;
    }
}

#nullable enable annotations
namespace Snippet;
public class Recorded
{
    public readonly int Value;
    public readonly string Unit;
    public Recorded(int value, string unit)
    {
        this.Value = value;
        this.Unit = unit;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.Value);
        string t3 = this.Unit;
        return ((t2 + " ") + t3);
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Reading?(Recorded? value)
    {
        if ((value is null))
        {
            return default(Reading);
        }
        return new Reading(default(System.ValueTuple), value.Value, value.Unit);
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Recorded?(Reading? value)
    {
        if ((value is null))
        {
            return default(Recorded);
        }
        return new Recorded(default(System.ValueTuple), value.Value, value.Unit);
    }
    internal Recorded(System.ValueTuple arg0, int arg1, string arg2)
    {
        this.Value = arg1;
        this.Unit = arg2;
    }
}
