#nullable enable annotations
using Console = System.Console;
namespace Widening;
public class Program
{
    public static void PrintNext(object value)
    {
        int i = default(int);
        {
            object t1 = value;
            bool t2 = (((object)t1) is int);
            if (t2)
            {
                i = ((int)((object)t1));
                Console.WriteLine(MistText.Format(((object)(i + 1))));
            }
        }
    }
    public static void Main()
    {
        Box_Of_Int32 box = new Box_Of_Int32(42);
        Box_Of_Unknown view = ((Box_Of_Unknown)box);
        Program.PrintNext(view.Value);
        Box_Of_Int32 ints = default(Box_Of_Int32);
        {
            Box_Of_Unknown t2 = view;
            bool t3 = (((object)t2) is Box_Of_Int32);
            if (t3)
            {
                ints = ((Box_Of_Int32)((object)t2));
                ints.Value = 7;
            }
        }
        Console.WriteLine(MistText.Format(((object)box.Value)));
    }
}

#nullable enable annotations
namespace Widening;
public class Box_Of_Int32 : Box_Of_Unknown
{
    public int Value;
    public Box_Of_Int32(int value)
    {
        this.Value = value;
    }
    object Box_Of_Unknown.Value
    {
        get
        {
            return this.Value;
        }
    }
}

#nullable enable annotations
namespace Widening;
public interface Box_Of_Unknown
{
    public object Value { get; }
}
