#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class MoveDemo
{
    public static void Consume(Handle h)
    {
        Console.WriteLine(("consumed=" + h.Describe()));
    }
    public static void Main()
    {
        Handle h1 = new Handle(10);
        Console.WriteLine(("before move=" + h1.Describe()));
        Handle h2 = h1;
        Console.WriteLine(("after move to h2=" + h2.Describe()));
        MoveDemo.Consume(h2);
        Console.WriteLine("transfer complete");
    }
}

#nullable enable annotations
namespace Snippet;
public class Handle
{
    public int Id;
    public Handle(int id)
    {
        this.Id = id;
    }
    public string Describe()
    {
        return (("Handle(" + MistText.Format(this.Id)) + ")");
    }
}
