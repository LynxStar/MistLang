using global::Standard;

namespace PurityAccessors;

public class Dial
{
    public int Level { get; set; }

    public Dial()
    {
        this.Level = default(int);
    }

    public static Dial __CreateDefault()
    {
        return new Dial();
    }
}

public class Program
{
    public static int Turned(int by)
    {
        global::PurityAccessors.Dial dial = new global::PurityAccessors.Dial();
        dial.Level = 4;
        dial.Level = dial.Level + by;
        return dial.Level;
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Turned(3)={Turned(3)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
