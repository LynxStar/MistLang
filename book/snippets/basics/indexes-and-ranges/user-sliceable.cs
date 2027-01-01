#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Shelf shelf = new Shelf();
        {
            string[] t5 = shelf[new System.Range(new System.Index(1, false), new System.Index(3, false))];
            int t6 = t5.Length;
            int index = 0;
            while ((index < t6))
            {
                string book = t5[index];
                Console.WriteLine(book);
                index = (index + 1);
            }
        }
        Tape tape = new Tape();
        Console.WriteLine(tape[new System.Range(new System.Index(2, false), new System.Index(5, false))]);
        Console.WriteLine(tape[new System.Range(new System.Index(3, true), new System.Index(0, true))]);
        string first = default(string);
        string[] rest = default(string[]);
        {
            Shelf t20 = shelf;
            bool t23;
            if ((t20.Count >= 1))
            {
                int t24 = 0;
                first = t20[t24];
                System.Range t28 = new System.Range(new System.Index(1, false), new System.Index(0, true));
                rest = t20[t28];
                t23 = true;
            }
            else
            {
                t23 = false;
            }
            if (t23)
            {
                string t30 = first;
                string t32 = MistText.Format(rest.Length);
                Console.WriteLine((((t30 + " then ") + t32) + " more"));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Shelf
{
    private string[] books = Shelf.Initialize_books();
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
    public string[] this[System.Range range]
    {
        get
        {
            int t2 = this.books.Length;
            range.GetOffsetAndLength(t2);
            return this.books[range];
        }
    }
    internal static string[] Initialize_books()
    {
        string[] t1 = new string[4];
        t1[0] = "Dune";
        t1[1] = "Emma";
        t1[2] = "Ivanhoe";
        t1[3] = "Kim";
        return t1;
    }
}

#nullable enable annotations
namespace Snippet;
public class Tape
{
    public int Length
    {
        get
        {
            return 10;
        }
    }
    public string this[System.Range range]
    {
        get
        {
            int t1 = this.Length;
            System.ValueTuple<int, int> offsets = range.GetOffsetAndLength(t1);
            string t3 = MistText.Format(offsets.Item1);
            string t5 = MistText.Format(offsets.Item2);
            return ((("start=" + t3) + " length=") + t5);
        }
    }
}
