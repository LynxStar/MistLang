#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Countdown countdown = new Countdown(3);
        {
            Countdown.Enumerator t1 = countdown.GetEnumerator();
            while (t1.MoveNext())
            {
                int n = t1.Current;
                Console.WriteLine(("T-" + MistText.Format(n)));
            }
        }
        Console.WriteLine("Liftoff!");
    }
}

#nullable enable annotations
namespace Snippet;
internal class Countdown : System.Collections.Generic.IEnumerable<int>
{
    private int start;
    public Countdown(int start)
    {
        this.start = start;
    }
    public Countdown.Enumerator GetEnumerator()
    {
        return new Countdown.Enumerator(this.start);
    }
    System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator()
    {
        return this.GetEnumerator();
    }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }
    public struct Enumerator : System.Collections.Generic.IEnumerator<int>
    {
        private int current;
        public Enumerator(int start)
        {
            int t2 = (start + 1);
            this.current = t2;
        }
        public bool MoveNext()
        {
            int t2 = (this.current - 1);
            this.current = t2;
            return (this.current >= 0);
        }
        public readonly int Current
        {
            get
            {
                return this.current;
            }
        }
        void System.Collections.IEnumerator.Reset()
        {
            throw new System.NotSupportedException();
        }
        void System.IDisposable.Dispose()
        {
        }
        object System.Collections.IEnumerator.Current
        {
            get
            {
                return this.Current;
            }
        }
    }
}
