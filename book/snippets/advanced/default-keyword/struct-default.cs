#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Container c1 = new Container();
        Container c2 = new Container(default(System.ValueTuple), 42, "defaulted");
        string t2 = MistText.Format(c1.Code);
        string t3 = c1.Label;
        Console.WriteLine(((("new Container() = Code=" + t2) + ", Label=") + t3));
        string t8 = MistText.Format(c2.Code);
        string t9 = c2.Label;
        Console.WriteLine(((("default(Container) = Code=" + t8) + ", Label=") + t9));
    }
}

#nullable enable annotations
namespace Snippet;
public readonly struct Container
{
    public readonly int Code;
    public readonly string Label;
    public Container()
    {
        this.Code = 99;
        this.Label = "constructed";
    }
    internal Container(System.ValueTuple arg0, int arg1, string arg2)
    {
        this.Code = arg1;
        this.Label = arg2;
    }
}
