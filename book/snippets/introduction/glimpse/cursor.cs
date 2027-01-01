#nullable enable annotations
using Console = System.Console;
namespace Cursors;
public class Program
{
    public static Counter.Cursor Second(Counter items)
    {
        Counter.Cursor first = items.Start();
        return items.Next(first);
    }
    public static void Main()
    {
        Counter.Cursor second = Program.Second(new Counter());
        Console.WriteLine(MistText.Format(((object)second.Index)));
    }
}

#nullable enable annotations
namespace Cursors;
public interface ISequence
{
}

#nullable enable annotations
namespace Cursors;
public class Counter : ISequence
{
    public Counter.Cursor Start()
    {
        return new Counter.Cursor(0);
    }
    public Counter.Cursor Next(Counter.Cursor at)
    {
        return new Counter.Cursor((at.Index + 1));
    }
    public struct Cursor
    {
        public int Index;
        public Cursor(int index)
        {
            this.Index = index;
        }
    }
}
