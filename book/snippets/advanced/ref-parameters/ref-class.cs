#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void ReplaceContainer(ref Container c)
    {
        c = new Container(999);
    }
    public static void Main()
    {
        Container box = new Container(42);
        Console.WriteLine(("before: " + box.Describe()));
        Program.ReplaceContainer(ref box);
        Console.WriteLine(("after: " + box.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Container
{
    public int Value;
    public Container(int value)
    {
        this.Value = value;
    }
    public string Describe()
    {
        return (("Container(" + MistText.Format(this.Value)) + ")");
    }
}
