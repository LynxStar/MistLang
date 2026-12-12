using global::Standard;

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
        var count = (global::Snippet.Counter)global::MistContext.Peek<global::Snippet.Counter>();
        return count.Value;
    }

    public static void Bump()
    {
        var count = (global::Snippet.Counter)global::MistContext.Peek<global::Snippet.Counter>();
        count.Value = count.Value + 1;
    }

    public static void Main()
    {
        global::Snippet.Counter counter = new global::Snippet.Counter(1);
        {
            var __e1 = counter;
            global::MistContext.Push<global::Snippet.Counter>(__e1);
            try
            {
                global::System.Console.WriteLine(Read().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
                Bump();
                global::System.Console.WriteLine(Read().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
            }
            finally
            {
                global::MistContext.Pop<global::Snippet.Counter>();
            }
        }
        global::System.Console.WriteLine(counter.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
