using Standard;

namespace Effects;

public class Counter
{
    private int total;

    public Counter()
    {
        this.total = default(int);
        this.total = 0;
    }

    public void Add(int n)
    {
        this.total += n;
    }

    public int Read()
    {
        return this.total;
    }
}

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
        System.Console.WriteLine(Sum(19, 23).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
