#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void ReadSensor(in Sensor s)
    {
        Console.WriteLine(("reading=" + s.Describe()));
    }
    public static void Main()
    {
        Sensor s = new Sensor(42);
        Program.ReadSensor(in s);
        s.Reading = 100;
        Console.WriteLine(("after=" + s.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Sensor
{
    public int Reading;
    public Sensor(int reading)
    {
        this.Reading = reading;
    }
    public string Describe()
    {
        return (("Sensor(" + MistText.Format(this.Reading)) + ")");
    }
}
