#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class LentFrozenDemo
{
    public static void WithFrozenRef(Sensor s)
    {
        Console.WriteLine(("frozen view=" + MistText.Format(s.GetReading())));
    }
    public static void Main(string[] args)
    {
        Sensor s = new Sensor(1, 100);
        LentFrozenDemo.WithFrozenRef(s);
        s.SetReading(200);
        Console.WriteLine(("after thaw=" + s.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Sensor
{
    public int Id;
    public int Reading;
    public Sensor(int id, int reading)
    {
        this.Id = id;
        this.Reading = reading;
    }
    public int GetReading()
    {
        return this.Reading;
    }
    public void SetReading(int r)
    {
        this.Reading = r;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.Id);
        string t4 = MistText.Format(this.Reading);
        return (((("Sensor(" + t2) + ", ") + t4) + ")");
    }
}
