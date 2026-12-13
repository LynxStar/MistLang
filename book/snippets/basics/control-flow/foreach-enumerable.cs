using global::Standard;

namespace Snippet;

internal class Countdown : global::System.Collections.Generic.IEnumerable<int>
{
    private int start;

    public Countdown(int start)
    {
        this.start = default(int);
        this.start = start;
    }

    public global::Snippet.Countdown.Enumerator GetEnumerator()
    {
        return new global::Snippet.Countdown.Enumerator(this.start);
    }

    global::System.Collections.Generic.IEnumerator<int> global::System.Collections.Generic.IEnumerable<int>.GetEnumerator() => GetEnumerator();

    global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Enumerator : global::System.Collections.Generic.IEnumerator<int>
    {
        private int current;

        public Enumerator(int start)
        {
            this.current = default(int);
            this.current = start + 1;
        }

        private Enumerator(int p0, global::Mist.Emission.CSharp.__StructInit marker)
        {
            this.current = p0;
        }

        internal static Enumerator __FromParts(int p0, global::Mist.Emission.CSharp.__StructInit marker)
        {
            return new Enumerator(p0, default(global::Mist.Emission.CSharp.__StructInit));
        }

        public readonly int Current
        {
            get => this.current;
        }

        public bool MoveNext()
        {
            this.current = this.current - 1;
            return this.current >= 0;
        }

        object global::System.Collections.IEnumerator.Current => Current;

        public void Reset() { throw new global::System.NotSupportedException(); }

        public void Dispose() { }
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Countdown countdown = new global::Snippet.Countdown(3);
        foreach (int n in countdown)
        {
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"T-{n}"));
        }
        global::System.Console.WriteLine("Liftoff!");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
