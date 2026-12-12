using global::Standard;

namespace Snippet;

public class Sensor
{
    public int Id;
    public int Reading;

    public Sensor(int id, int reading)
    {
        this.Id = default(int);
        this.Reading = default(int);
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
        return global::System.FormattableString.Invariant($"Sensor({this.Id}, {this.Reading})");
    }
}

public class LentFrozenDemo
{
    public static void WithFrozenRef(global::Snippet.Sensor s)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"frozen view={s.GetReading()}"));
    }

    public static void Main(string[] args)
    {
        global::Snippet.Sensor s = new global::Snippet.Sensor(1, 100);
        WithFrozenRef(s);
        s.SetReading(200);
        global::System.Console.WriteLine($"after thaw={s.Describe()}");
    }

    public LentFrozenDemo()
    {
    }

    public static LentFrozenDemo __CreateDefault()
    {
        return new LentFrozenDemo();
    }
}
