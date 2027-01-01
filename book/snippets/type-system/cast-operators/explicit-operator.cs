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
    public static explicit operator Kelvin(Celsius c)
    {
        return new Kelvin((c.GetDegrees() + 273.15D));
    }
}

#nullable enable annotations
namespace Snippet;
public class Kelvin
{
    private double degrees;
    public Kelvin(double degrees)
    {
        this.degrees = degrees;
    }
    public string Describe()
    {
        return (MistText.Format(this.degrees) + " K");
    }
}
