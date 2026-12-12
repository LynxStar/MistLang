using global::Standard;

namespace Snippet;

public interface IIterator<Cursor>
    where Cursor : struct
{
    Cursor CreateCursor(int pos);
}

internal class RangeIterator : global::Snippet.IIterator<global::Snippet.RangeIterator.Cursor>
{
    public global::Snippet.RangeIterator.Cursor CreateCursor(int pos)
    {
        return new global::Snippet.RangeIterator.Cursor(pos);
    }

    public RangeIterator()
    {
    }

    public static RangeIterator __CreateDefault()
    {
        return new RangeIterator();
    }

    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Cursor
    {
        public int Position;

        public Cursor(int pos)
        {
            this.Position = default(int);
            this.Position = pos;
        }

        private Cursor(int p0, global::Mist.Emission.CSharp.__StructInit marker)
        {
            this.Position = p0;
        }

        internal static Cursor __FromParts(int p0, global::Mist.Emission.CSharp.__StructInit marker)
        {
            return new Cursor(p0, default(global::Mist.Emission.CSharp.__StructInit));
        }
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.RangeIterator iter = new global::Snippet.RangeIterator();
        global::Snippet.RangeIterator.Cursor cursor = iter.CreateCursor(42);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"cursor.Position={cursor.Position}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
