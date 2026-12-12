using global::Standard;

namespace Snippet;

public class Celsius
{
    private double degrees;

    public Celsius(double degrees)
    {
        this.degrees = default(double);
        this.degrees = degrees;
    }

    public double GetDegrees()
    {
        return this.degrees;
    }

    public static explicit operator global::Snippet.Kelvin(global::Snippet.Celsius c)
    {
        return new global::Snippet.Kelvin(c.GetDegrees() + 273.15);
    }
}

public class Kelvin
{
    private double degrees;

    public Kelvin(double degrees)
    {
        this.degrees = default(double);
        this.degrees = degrees;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"{this.degrees} K");
    }
}
