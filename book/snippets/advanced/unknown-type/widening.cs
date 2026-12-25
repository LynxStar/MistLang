using Standard;

namespace Snippet;

public class MyList<T> : MyListǀ1ǀAny
{
    public int count;
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public T item0;
    int MyListǀ1ǀAny.ǀCall_Size() => this.Size();
    object MyListǀ1ǀAny.ǀCall_GetAt(int index) => this.GetAt(index);

    public MyList(T empty)
    {
        this.count = default(int);
        this.count = 0;
        MistǀReceiver<T>.Rebind(ref this.item0, empty);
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
        MistǀReceiver<T>.Rebind(ref this.item0, value);
        this.count = this.count + 1;
    }
}

public interface MyListǀ1ǀAny
{
    int ǀCall_Size();
    object ǀCall_GetAt(int index);
}

public class Program
{
    public static void Main(string[] args)
    {
        MyList<int> ints = new MyList<int>(0);
        ints.Add(42);
        Snippet.MyListǀ1ǀAny widened = ints;
        System.Console.WriteLine(System.FormattableString.Invariant($"size: {((Snippet.MyListǀ1ǀAny)(object)widened).ǀCall_Size()}"));
        object first = ((Snippet.MyListǀ1ǀAny)(object)widened).ǀCall_GetAt(0);
        {
            if (first is int number)
            {
                System.Console.WriteLine(System.FormattableString.Invariant($"first: {number}"));
            }
        }
        {
            if (widened is MyList<int> narrowed)
            {
                narrowed.Add(7);
                System.Console.WriteLine(System.FormattableString.Invariant($"narrowed size: {narrowed.Size()}"));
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
