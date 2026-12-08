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
        var count = (Snippet.Counter)MistContext.Peek<Snippet.Counter>();
        return count.Value;
    }

    public static void Bump()
    {
        var count = (Snippet.Counter)MistContext.Peek<Snippet.Counter>();
        count.Value = count.Value + 1;
    }

    public static void Main()
    {
        Snippet.Counter counter = new Snippet.Counter(1);
        {
            var __e1309 = counter;
            MistContext.Push<Snippet.Counter>(__e1309);
            try
            {
                System.Console.WriteLine(Read().ToString(System.Globalization.CultureInfo.InvariantCulture));
                Bump();
                System.Console.WriteLine(Read().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            finally
            {
                MistContext.Pop<Snippet.Counter>();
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
