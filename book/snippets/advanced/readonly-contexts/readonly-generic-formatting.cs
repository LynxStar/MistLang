using Standard;
using System;

namespace Snippet;

public class Celsius : IFormattable
{
    public double Degrees;

    public Celsius(double degrees)
    {
        this.Degrees = default(double);
        this.Degrees = degrees;
    }

    public string ToString(string? format, IFormatProvider? provider)
    {
        return FormattableString.Invariant($"{this.Degrees} C");
    }
}

public class Program
{
    public static string Label<T>(T value)
    {
        return $"[{MistInvariant.Text(value)}]";
    }

    public static void Main(string[] args)
    {
        Console.WriteLine(Label<Celsius>(new Celsius(21.5)));
        Console.WriteLine(Label<int>(7));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
