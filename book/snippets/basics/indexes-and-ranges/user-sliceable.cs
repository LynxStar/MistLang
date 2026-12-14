using global::Standard;

namespace Snippet;

public class Shelf
{
    private string[] books = new string[] { "Dune", "Emma", "Ivanhoe", "Kim" };

    public int Count
    {
        get
        {
            return 4;
        }
    }

    public string this[int index]
    {
        get
        {
            return this.books[index];
        }
    }

    public string[] this[global::System.Range range]
    {
        get
        {
            range.GetOffsetAndLength(this.books.Length);
            return this.books[range];
        }
    }

    public Shelf()
    {
    }

    public static Shelf __CreateDefault()
    {
        return new Shelf();
    }
}

public class Tape
{
    public int Length
    {
        get
        {
            return 10;
        }
    }

    public string this[global::System.Range range]
    {
        get
        {
            (int Offset, int Length) offsets = range.GetOffsetAndLength(Length);
            return global::System.FormattableString.Invariant($"start={offsets.Offset} length={offsets.Length}");
        }
    }

    public Tape()
    {
    }

    public static Tape __CreateDefault()
    {
        return new Tape();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Shelf shelf = new global::Snippet.Shelf();
        foreach (string book in shelf[1..3])
        {
            global::System.Console.WriteLine(book);
        }
        global::Snippet.Tape tape = new global::Snippet.Tape();
        global::System.Console.WriteLine(tape[2..5]);
        global::System.Console.WriteLine(tape[^3..]);
        {
            if (shelf is [var first, .. var rest])
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"{first} then {rest.Length} more"));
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
