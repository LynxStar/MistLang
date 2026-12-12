using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Celsius
{
    public double Degrees;

    public Celsius(double degrees)
    {
        this.Degrees = default(double);
        this.Degrees = degrees;
    }

    private Celsius(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Degrees = p0;
    }

    internal static Celsius __FromParts(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Celsius(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public static explicit operator global::Snippet.Fahrenheit(global::Snippet.Celsius c)
    {
        return new global::Snippet.Fahrenheit(c.Degrees * 9.0 / 5.0 + 32.0);
    }
}

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Fahrenheit
{
    public double Degrees;

    public Fahrenheit(double degrees)
    {
        this.Degrees = default(double);
        this.Degrees = degrees;
    }

    private Fahrenheit(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Degrees = p0;
    }

    internal static Fahrenheit __FromParts(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Fahrenheit(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Celsius boiling = new global::Snippet.Celsius(100.0);
        global::Snippet.Fahrenheit f = ((global::Snippet.Fahrenheit)(boiling));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"{f.Degrees} F"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
