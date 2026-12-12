using global::Standard;

namespace Snippet;

internal class Program
{
    public static void Main(string[] args)
    {
        object box = new { X = 10, Y = 20 };
        global::System.Console.WriteLine($"box is object: {box is object}");
        {
            if ((box is not null and var __e1 && ((dynamic)__e1).X is var x && ((dynamic)__e1).Y is var y))
            {
                global::System.Console.WriteLine($"X={(global::MistInvariant.Text(x))} Y={(global::MistInvariant.Text(y))}");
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
