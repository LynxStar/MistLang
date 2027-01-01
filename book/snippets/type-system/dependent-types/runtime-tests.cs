#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Tests(int n, object thing)
    {
        object t1 = thing;
        int t2 = n;
        bool t4;
        if ((((object)t1) is Ring_Of_Runtime_Int32))
        {
            int t5 = ((Ring_Of_Runtime_Int32)((object)t1)).__value_Snippet_Ring___Capacity;
            t4 = ((t5 >= 11) && (t5 <= 29));
        }
        else
        {
            t4 = false;
        }
        bool isRing = t4;
        Console.WriteLine(("is a Ring<n>: " + MistText.Format(isRing)));
        Ring_Of_Runtime_Int32 found = default(Ring_Of_Runtime_Int32);
        {
            bool t11;
            if ((n == 15))
            {
                object t14 = thing;
                int t15 = n;
                bool t17;
                if ((((object)t14) is Ring_Of_Runtime_Int32))
                {
                    bool t20;
                    if ((((Ring_Of_Runtime_Int32)((object)t14)).__value_Snippet_Ring___Capacity == 15))
                    {
                        found = ((Ring_Of_Runtime_Int32)((object)t14));
                        t20 = true;
                    }
                    else
                    {
                        t20 = false;
                    }
                    t17 = t20;
                }
                else
                {
                    t17 = false;
                }
                t11 = t17;
            }
            else
            {
                t11 = false;
            }
            if (t11)
            {
                Console.WriteLine(("found a Ring<15>: " + MistText.Format(found.__value_Snippet_Ring___Capacity)));
            }
        }
        bool anyRing = ((((object)thing) is Ring_Of_Runtime_Int32) && true);
        Console.WriteLine(("is any Ring: " + MistText.Format(anyRing)));
    }
    public static void Main()
    {
        int t1 = ((int)15);
        Program.Tests(t1, ((object)new Ring_Of_Runtime_Int32(20)));
        int t4 = ((int)15);
        Program.Tests(t4, ((object)new Ring_Of_Runtime_Int32(15)));
        int t7 = ((int)15);
        object t8 = ((object)"text");
        Program.Tests(t7, t8);
    }
}

#nullable enable annotations
namespace Snippet;
public class Ring_Of_Runtime_Int32
{
    internal int __value_Snippet_Ring___Capacity;
    public Ring_Of_Runtime_Int32(int Capacity)
    {
        this.__value_Snippet_Ring___Capacity = Capacity;
    }
}
