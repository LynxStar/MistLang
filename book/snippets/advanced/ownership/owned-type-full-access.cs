#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class OwnedTypeFullAccessDemo
{
    public static void Main()
    {
        Accumulator a = new Accumulator(100);
        a.Add(5);
        a.Add(20);
        Console.WriteLine(("owned type=" + a.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Accumulator
{
    private int Total;
    public Accumulator(int seed)
    {
        this.Total = seed;
    }
    public void Add(int amount)
    {
        int t3 = (this.Total + amount);
        this.Total = t3;
    }
    public string Describe()
    {
        return (("Accumulator(Total=" + MistText.Format(this.Total)) + ")");
    }
}
