using Standard;

namespace Snippet;

public class Ring
{
    public readonly int __Capacity;

    public int Size()
    {
        return __Capacity;
    }

    public Ring(int __Capacity)
    {
        this.__Capacity = __Capacity;
    }

    public static Ring __CreateDefault(int __Capacity)
    {
        return new Ring(__Capacity);
    }
}

public class Program
{
    public static void Tests(int n, object thing)
    {
        bool isRing = (thing is Snippet.Ring __e1309 && __e1309.__Capacity >= 11 && __e1309.__Capacity <= 29);
        System.Console.WriteLine($"is a Ring<n>: {isRing}");
        {
            if (n == 15 && (thing is Snippet.Ring found && found.__Capacity == 15))
            {
                System.Console.WriteLine(System.FormattableString.Invariant($"found a Ring<15>: {found.__Capacity}"));
            }
        }
        bool anyRing = thing is Snippet.Ring;
        System.Console.WriteLine($"is any Ring: {anyRing}");
    }

    public static void Main()
    {
        Tests(15, new Snippet.Ring(20));
        Tests(15, new Snippet.Ring(15));
        Tests(15, "text");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
