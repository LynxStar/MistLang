#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Report(Panel panel)
    {
        return (panel.Main.Level + panel.Main.Doubled());
    }
    public static void Main(string[] args)
    {
        Panel panel = new Panel();
        panel.Main.Raise();
        Console.WriteLine(("report=" + MistText.Format(Program.Report(panel))));
    }
}

#nullable enable annotations
namespace Snippet;
public class Gauge
{
    public int Level;
    public Gauge(int level)
    {
        this.Level = level;
    }
    public int Doubled()
    {
        return (this.Level * 2);
    }
    public void Raise()
    {
        int t2 = (this.Level + 1);
        this.Level = t2;
    }
}

#nullable enable annotations
namespace Snippet;
public class Panel
{
    public Gauge Main = Panel.Initialize_Main();
    internal static Gauge Initialize_Main()
    {
        return new Gauge(3);
    }
}
