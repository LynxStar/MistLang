#nullable enable annotations
using Console = System.Console;
namespace PurityAccessors;
public class Program
{
    public static int Turned(int by)
    {
        Dial dial = new Dial();
        dial.Level = 4;
        dial.Level = (dial.Level + by);
        return dial.Level;
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("Turned(3)=" + MistText.Format(Program.Turned(3))));
    }
}

#nullable enable annotations
namespace PurityAccessors;
public class Dial
{
    public int Level { get; set; }
}
