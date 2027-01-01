#nullable enable annotations
using Console = System.Console;
namespace StampableDefaults;
public class Program
{
    private static Mode First()
    {
        Mode[] t1 = new Mode[4];
        int t2 = t1.Length;
        int index = 0;
        while ((index < t2))
        {
            Mode t4 = Mode.Idle;
            t1[index] = t4;
            index = (index + 1);
        }
        Mode[] items = t1;
        return items[0];
    }
    public static void Main(string[] args)
    {
        Mode[] t1 = new Mode[2];
        int t2 = t1.Length;
        int index = 0;
        while ((index < t2))
        {
            Mode t4 = Mode.Idle;
            t1[index] = t4;
            index = (index + 1);
        }
        Mode[] modes = t1;
        int[] levels = new int[2];
        Port[] ports = new Port[2];
        string t8 = MistText.Format(modes[1]);
        string t11 = MistText.Format(levels[1]);
        string t14 = MistText.Format(ports[1].Value);
        Console.WriteLine(((((t8 + ", ") + t11) + ", ") + t14));
        Console.WriteLine(MistText.Format(((object)MistText.Format(Program.First()))));
    }
}

#nullable enable annotations
namespace StampableDefaults;
public enum Mode : byte
{
    Active = 0,
    Idle = 1,
    Paused = 2,
}

#nullable enable annotations
namespace StampableDefaults;
public readonly struct Port
{
    public readonly ushort Value;
    public static implicit operator ushort(Port value)
    {
        return value.Value;
    }
    public static explicit operator Port(ushort value)
    {
        return new Port(value);
    }
    internal Port(ushort value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}
