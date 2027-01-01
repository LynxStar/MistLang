#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        Weight w = new Weight(72.5D, "kg");
        Kelvin kelvin = ((Kelvin)w);
        Console.WriteLine(kelvin.Describe());
    }
}

#nullable enable annotations
namespace Snippet;
public class Measurement
{
    private string unit;
    public Measurement(string unit)
    {
        this.unit = unit;
    }
}

#nullable enable annotations
namespace Snippet;
public class Weight : Measurement
{
    private double value;
    public Weight(double value, string unit) : base(unit)
    {
        this.value = value;
    }
    public double GetValue()
    {
        return this.value;
    }
    public static explicit operator Kelvin(Weight w)
    {
        return new Kelvin(w.GetValue());
    }
}
