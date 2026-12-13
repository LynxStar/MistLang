using global::Standard;
using global::System;

namespace Snippet;

public class Celsius : global::System.IFormattable
{
    public double Degrees;

    public Celsius(double degrees)
    {
        this.Degrees = default(double);
        this.Degrees = degrees;
    }

    public string ToString(string? format, global::System.IFormatProvider? provider)
    {
        return global::System.FormattableString.Invariant($"{this.Degrees} C");
    }
}

public class Program
{
    public static string Label<T>(T value)
    {
        return $"[{(global::MistInvariant.Text(value))}]";
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(Label<global::Snippet.Celsius>(new global::Snippet.Celsius(21.5)));
        global::System.Console.WriteLine(Label<int>(7));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
