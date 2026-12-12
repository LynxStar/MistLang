using global::Standard;

namespace Snippet;

public class Consumers
{
    public static int GetInt()
    {
        var n = (int)global::MistContext.Peek<int>();
        return n;
    }

    public Consumers()
    {
    }

    public static Consumers __CreateDefault()
    {
        return new Consumers();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        {
            var count = 10;
            global::MistContext.Push<int>(count);
            try
            {
                global::System.Console.WriteLine(global::Snippet.Consumers.GetInt().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
                {
                    var __e1 = 99;
                    global::MistContext.Push<int>(__e1);
                    try
                    {
                        global::System.Console.WriteLine(global::Snippet.Consumers.GetInt().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
                    }
                    finally
                    {
                        global::MistContext.Pop<int>();
                    }
                }
                global::System.Console.WriteLine(global::Snippet.Consumers.GetInt().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
            }
            finally
            {
                global::MistContext.Pop<int>();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
