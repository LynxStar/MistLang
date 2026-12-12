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

    public static implicit operator global::Snippet.Fahrenheit(global::Snippet.Celsius c)
    {
        return new global::Snippet.Fahrenheit(c.GetDegrees() * 1.8 + 32.0);
    }
}

public class Fahrenheit
{
    private double degrees;

    public Fahrenheit(double degrees)
    {
        this.degrees = default(double);
        this.degrees = degrees;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"{this.degrees} F");
    }
}
