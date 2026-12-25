using Standard;

namespace Cursors;

public interface ISequence<Cursor>
    where Cursor : struct
{
    Cursor Start();

    Cursor Next(Cursor at);
}

public class Counter : ISequence<Counter.Cursor>
{
    public Counter.Cursor Start()
    {
        return new Counter.Cursor(0);
    }

    public Counter.Cursor Next(Counter.Cursor at)
    {
        return new Counter.Cursor(at.Index + 1);
    }

    public Counter()
    {
    }

    public static Counter __CreateDefault()
    {
        return new Counter();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Cursor
    {
        public int Index;

        public Cursor(int index)
        {
            this.Index = default(int);
            this.Index = index;
        }

        private Cursor(int p0, Mist.Emission.CSharp.__StructInit marker)
        {
            this.Index = p0;
        }

        internal static Cursor __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
        {
            return new Cursor(p0, default(Mist.Emission.CSharp.__StructInit));
        }
    }
}

public class Program
{
    public static __associated_0_0 Second<T, __associated_0_0>(T items)
        where T : ISequence<__associated_0_0>
        where __associated_0_0 : struct
    {
        __associated_0_0 first = items.Start();
        return items.Next(first);
    }

    public static void Main()
    {
        Counter.Cursor second = Second<Counter, Counter.Cursor>(new Counter());
        System.Console.WriteLine(second.Index.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
