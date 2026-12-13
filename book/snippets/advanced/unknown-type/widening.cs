using global::Standard;

namespace Snippet;

public class MyList<T>
{
    public int count;
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T item0;

    public MyList()
    {
        this.count = default(int);
        this.count = 0;
    }

    public int Size()
    {
        return this.count;
    }

    public T GetAt(int index)
    {
        return this.item0;
    }

    public void Add(T value)
    {
        this.item0 = value;
        this.count = this.count + 1;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.MyList<int> ints = new global::Snippet.MyList<int>();
        ints.Add(42);
        dynamic widened = ints;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"size: {widened.Size()}"));
        object first = widened.GetAt(0);
        {
            if (first is int number)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"first: {number}"));
            }
        }
        {
            if (widened is global::Snippet.MyList<int> narrowed)
            {
                narrowed.Add(7);
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"narrowed size: {narrowed.Size()}"));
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
