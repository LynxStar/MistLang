using Standard;

namespace Snippet;

public interface IDescribable
{
    string Describe();
}

public class Sensor : IDescribable
{
    public string GetReading()
    {
        return "Temperature: 23C";
    }

    public Sensor()
    {
    }

    public static Sensor __CreateDefault()
    {
        return new Sensor();
    }

    string IDescribable.Describe() => this.GetReading();

    protected string __conformanceλ536e69707065742e53656e736f72_0_0() => this.GetReading();
}

public class Actuator : IDescribable
{
    public string GetStatus()
    {
        return "Motor: active";
    }

    public Actuator()
    {
    }

    public static Actuator __CreateDefault()
    {
        return new Actuator();
    }

    string IDescribable.Describe() => this.GetStatus();

    protected string __conformanceλ536e69707065742e4163747561746f72_0_0() => this.GetStatus();
}

public class Program
{
    private static void PrintInfo(IDescribable item)
    {
        System.Console.WriteLine(item.Describe());
    }

    public static void Main(string[] args)
    {
        Sensor sensor = new Sensor();
        Actuator actuator = new Actuator();
        PrintInfo(sensor);
        PrintInfo(actuator);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
