using Standard;

namespace Snippet;

public interface Shape
{
    int Area(Counter calls);
}

public class Counter
{
    public int Calls;

    public Counter()
    {
        this.Calls = default(int);
    }

    public static Counter __CreateDefault()
    {
        return new Counter();
    }
}

public class Square : Shape
{
    public int Side = 4;

    public int Area(Counter calls)
    {
        return this.Side * this.Side + calls.Calls;
    }

    public Square()
    {
    }

    public static Square __CreateDefault()
    {
        return new Square();
    }
}

public class Program
{
    public static T Pick<T>(T first, T second, bool takeFirst)
    {
        if (takeFirst)
        {
            return first;
        }
        return second;
    }

    public static int Measure(Shape shape, Counter calls)
    {
        return shape.Area(calls);
    }

    public static void Main(string[] args)
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"area={Measure(new Square(), new Counter())}, pick={Pick<int>(1, 2, false)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
