using Standard;

namespace Snippet;

public class Picker
{
    public int Calls;
    public string Log = "";

    public int Next()
    {
        this.Calls++;
        int next = this.Calls - 1;
        {
            if (next is int and >= 0 and < 3 and var slot)
            {
                return slot;
            }
        }
        return 0;
    }

    public T Logged<T>(string step, T result)
    {
        this.Log += step + " ";
        return result;
    }

    public Picker()
    {
        this.Calls = default(int);
    }

    public static Picker __CreateDefault()
    {
        return new Picker();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        int[] items = new int[] { 10, 20, 30 };
        Picker picker = new Picker();
        items[picker.Next()] += 5;
        items[picker.Next()] *= 3;
        System.Console.WriteLine(System.FormattableString.Invariant($"{items[0]}, {items[1]}, {items[2]}; Next ran {picker.Calls} times"));
        Picker order = new Picker();
        items[order.Logged<int>("index", 2)] += order.Logged<int>("value", 100);
        System.Console.WriteLine(System.FormattableString.Invariant($"{order.Log}-> items[2] is {items[2]}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
