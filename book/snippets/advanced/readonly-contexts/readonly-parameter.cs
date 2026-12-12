using global::Standard;

namespace Snippet;

public class Gauge
{
    public int Level;

    public Gauge(int level)
    {
        this.Level = default(int);
        this.Level = level;
    }

    public int Doubled()
    {
        return this.Level * 2;
    }

    public void Raise()
    {
        this.Level = this.Level + 1;
    }
}

public class Panel
{
    public global::Snippet.Gauge Main = new global::Snippet.Gauge(3);

    public Panel()
    {
    }

    public static Panel __CreateDefault()
    {
        return new Panel();
    }
}

public class Program
{
    public static int Report(global::Snippet.Panel panel)
    {
        return panel.Main.Level + panel.Main.Doubled();
    }

    public static void Main(string[] args)
    {
        global::Snippet.Panel panel = new global::Snippet.Panel();
        panel.Main.Raise();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"report={Report(panel)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
