#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        object box = ((object)99);
        object t1 = box;
        System.Nullable<int> t2 = default(System.Nullable<int>);
        if ((((object)t1) is int))
        {
            t2 = new System.Nullable<int>(((int)((object)t1)));
        }
        System.Nullable<int> maybeInt = t2;
        int n = default(int);
        {
            System.Nullable<int> t6 = maybeInt;
            bool t7 = t6.HasValue;
            if (t7)
            {
                n = t6.Value;
                Console.WriteLine(("Got int: " + MistText.Format(n)));
            }
            else
            {
                Console.WriteLine("Not an int");
            }
        }
    }
}
