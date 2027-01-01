#nullable enable annotations
namespace Snippet;
public class Celsius
{
    private double degrees;
    public Celsius(double degrees)
    {
        this.degrees = degrees;
    }
    public double GetDegrees()
    {
        return this.degrees;
    }
    public static implicit operator Fahrenheit(Celsius c)
    {
        return new Fahrenheit(((c.GetDegrees() * 1.8D) + 32D));
    }
}

#nullable enable annotations
namespace Snippet;
public class Fahrenheit
{
    private double degrees;
    public Fahrenheit(double degrees)
    {
        this.degrees = degrees;
    }
    public string Describe()
    {
        return (MistText.Format(this.degrees) + " F");
    }
}
