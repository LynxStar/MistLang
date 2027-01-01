#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void PrintInfo(IDescribable item)
    {
        Console.WriteLine(item.Describe());
    }
    public static void Main(string[] args)
    {
        Sensor sensor = new Sensor();
        Actuator actuator = new Actuator();
        Program.PrintInfo(((IDescribable)sensor));
        Program.PrintInfo(((IDescribable)actuator));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IDescribable
{
    public string Describe();
}

#nullable enable annotations
namespace Snippet;
public class Sensor : IDescribable
{
    public string GetReading()
    {
        return "Temperature: 23C";
    }
    string IDescribable.Describe()
    {
        return this.GetReading();
    }
}

#nullable enable annotations
namespace Snippet;
public class Actuator : IDescribable
{
    public string GetStatus()
    {
        return "Motor: active";
    }
    string IDescribable.Describe()
    {
        return this.GetStatus();
    }
}
