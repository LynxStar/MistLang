#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        MyList_Of_Int32 ints = new MyList_Of_Int32(0);
        ints.Add(42);
        MyList_Of_Unknown widened = ((MyList_Of_Unknown)ints);
        Console.WriteLine(("size: " + MistText.Format(widened.Size())));
        object first = widened.GetAt(0);
        int number = default(int);
        {
            object t7 = first;
            bool t8 = (((object)t7) is int);
            if (t8)
            {
                number = ((int)((object)t7));
                Console.WriteLine(("first: " + MistText.Format(number)));
            }
        }
        MyList_Of_Int32 narrowed = default(MyList_Of_Int32);
        {
            MyList_Of_Unknown t12 = widened;
            bool t13 = (((object)t12) is MyList_Of_Int32);
            if (t13)
            {
                narrowed = ((MyList_Of_Int32)((object)t12));
                narrowed.Add(7);
                Console.WriteLine(("narrowed size: " + MistText.Format(narrowed.Size())));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class MyList_Of_Int32 : MyList_Of_Unknown
{
    public int count;
    public int item0;
    public MyList_Of_Int32(int empty)
    {
        this.count = 0;
        this.item0 = empty;
    }
    public int Size()
    {
        return this.count;
    }
    public int GetAt(int index)
    {
        return this.item0;
    }
    public void Add(int value)
    {
        this.item0 = value;
        int t2 = (this.count + 1);
        this.count = t2;
    }
    object MyList_Of_Unknown.GetAt(int arg0)
    {
        return this.GetAt(arg0);
    }
    ref int MyList_Of_Unknown.count
    {
        get
        {
            return ref this.count;
        }
    }
    object MyList_Of_Unknown.item0
    {
        get
        {
            return this.item0;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public interface MyList_Of_Unknown
{
    public int Size();
    public object GetAt(int arg0);
    public ref int count { get; }
    public object item0 { get; }
}
