#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Collections.Generic.List<int> list = new System.Collections.Generic.List<int>();
        list.Add(10);
        list.Add(20);
        list.Add(30);
        Console.WriteLine(("Count=" + MistText.Format(list.Count)));
        if ((list.Count > 0))
        {
            System.Collections.Generic.List<int> t9 = list;
            int t10 = ((int)0);
            Console.WriteLine(("First=" + MistText.Format(t9[t10])));
        }
        {
            System.Collections.Generic.List<int>.Enumerator t14 = list.GetEnumerator();
            while (t14.MoveNext())
            {
                int item = t14.Current;
                Console.WriteLine(("Item=" + MistText.Format(item)));
            }
        }
    }
}
