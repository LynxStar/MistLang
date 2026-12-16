using Standard;

namespace Snippet;

public class Container
{
    public int Value;

    public Container(int value)
    {
        this.Value = default(int);
        this.Value = value;
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"Container({this.Value})");
    }
}

public class Program
{
    private static void ReplaceContainer(ref Container c)
    {
        c = new Container(999);
    }

    public static void Main()
    {
        Container box = new Container(42);
        System.Console.WriteLine($"before: {box.Describe()}");
        ReplaceContainer(ref box);
        System.Console.WriteLine($"after: {box.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
