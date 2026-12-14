using global::Standard;

namespace Snippet;

public class Sensor
{
    public int Reading;

    public Sensor(int reading)
    {
        this.Reading = default(int);
        this.Reading = reading;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Sensor({this.Reading})");
    }
}

public class Program
{
    public static void ReadSensor(ref readonly global::Snippet.Sensor s)
    {
        global::System.Console.WriteLine($"reading={s.Describe()}");
    }

    public static void Main()
    {
        global::Snippet.Sensor s = new global::Snippet.Sensor(42);
        ReadSensor(in s);
        s.Reading = 100;
        global::System.Console.WriteLine($"after={s.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
