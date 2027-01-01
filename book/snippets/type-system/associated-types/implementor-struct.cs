#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        RangeIterator iter = new RangeIterator();
        RangeIterator.Cursor cursor = iter.CreateCursor(42);
        Console.WriteLine(("cursor.Position=" + MistText.Format(cursor.Position)));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IIterator
{
}

#nullable enable annotations
namespace Snippet;
internal class RangeIterator : IIterator
{
    public RangeIterator.Cursor CreateCursor(int pos)
    {
        return new RangeIterator.Cursor(pos);
    }
    public struct Cursor
    {
        public int Position;
        public Cursor(int pos)
        {
            this.Position = pos;
        }
    }
}
