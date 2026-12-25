using Standard;

namespace Snippet;

public class Counter
{
    public int Value;

    public Counter(int start)
    {
        this.Value = default(int);
        this.Value = start;
    }
}

public class Program
{
    public static int Read()
    {
        var count = (Counter)MistContext.Peek<Counter>();
        return count.Value;
    }

    public static void Bump()
    {
        var count = (Counter)MistContext.Peek<Counter>();
        count.Value = count.Value + 1;
    }

    public static void Main()
    {
        Counter counter = new Counter(1);
        {
            var __e1 = counter;
            MistContext.Push<Counter>(__e1);
            try
            {
                System.Console.WriteLine(Read().ToString(System.Globalization.CultureInfo.InvariantCulture));
                Bump();
                System.Console.WriteLine(Read().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            finally
            {
                MistContext.Pop<Counter>();
            }
        }
        System.Console.WriteLine(counter.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
