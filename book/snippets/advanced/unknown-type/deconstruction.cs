#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.ValueTuple<int, string> t1 = new System.ValueTuple<int, string>(7, "seven");
        System.ValueTuple<int, object> source = new System.ValueTuple<int, object>(t1.Item1, ((object)t1.Item2));
        System.ValueTuple<int, object> t5 = source;
        int num = t5.Item1;
        object data = t5.Item2;
        Console.WriteLine(("num=" + MistText.Format(num)));
        string ds = default(string);
        {
            object t8 = data;
            bool t9 = (((object)t8) is string);
            if (t9)
            {
                ds = ((string)((object)t8));
                Console.WriteLine(("data narrowed to string: " + ds));
            }
        }
    }
}
