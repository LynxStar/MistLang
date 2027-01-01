#nullable enable annotations
using Console = System.Console;
namespace Effects;
public class Program
{
    public static int Sum(int a, int b)
    {
        Counter counter = new Counter();
        counter.Add(a);
        counter.Add(b);
        return counter.Read();
    }
    public static void Main()
    {
        Console.WriteLine(MistText.Format(((object)Program.Sum(19, 23))));
    }
}

#nullable enable annotations
namespace Effects;
public class Counter
{
    private int total;
    public Counter()
    {
        this.total = 0;
    }
    public void Add(int n)
    {
        int t2 = (this.total + n);
        this.total = t2;
    }
    public int Read()
    {
        return this.total;
    }
}
