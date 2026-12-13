using global::Standard;

namespace Snippet;

public class Measurement
{
    private string unit;

    public Measurement(string unit)
    {
        this.unit = "";
        this.unit = unit;
    }
}

public class Weight : global::Snippet.Measurement
{
    private double value;

    public Weight(double value, string unit) : base(unit)
    {
        this.value = default(double);
        this.value = value;
    }

    public double GetValue()
    {
        return this.value;
    }

    public static explicit operator global::Snippet.Kelvin(global::Snippet.Weight w)
    {
        return new global::Snippet.Kelvin(w.GetValue());
    }
}

public class Program
{
    public static void Main()
    {
        global::Snippet.Weight w = new global::Snippet.Weight(72.5, "kg");
        global::Snippet.Kelvin kelvin = ((global::Snippet.Kelvin)(w));
        global::System.Console.WriteLine(kelvin.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
