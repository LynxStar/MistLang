namespace SliceableTypes.Interop;

public class Tape
{
    public int Count
    {
        get
        {
            Console.WriteLine("  read Count");
            return 6;
        }
    }

    public int this[int index]
    {
        get
        {
            return index + 1;
        }
    }

    public string Slice(int start, int length)
    {
        Console.WriteLine($"  Slice({start}, {length})");
        return $"tape[{start}+{length}]";
    }
}
