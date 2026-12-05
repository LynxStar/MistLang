using Standard;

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

public class Weight : Snippet.Measurement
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

    public static explicit operator Snippet.Kelvin(Snippet.Weight w)
    {
        return new Snippet.Kelvin(w.GetValue());
    }
}

public class Program
{
    public static void Main()
    {
        Snippet.Weight w = new Snippet.Weight(72.5, "kg");
        Snippet.Kelvin kelvin = ((Snippet.Kelvin)(w));
        System.Console.WriteLine(kelvin.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
