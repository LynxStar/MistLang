#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        int[] t1 = new int[3];
        t1[0] = 1;
        t1[1] = 2;
        t1[2] = 3;
        int[] numbers = t1;
        int[] t2 = numbers;
        System.Func<int, int> t5 = (int n) =>
        {
            return (n * 2);
        };
        System.Collections.Generic.IEnumerable<int> mapped = System.Linq.Enumerable.Select<int, int>(t2, t5);
        int[] t6 = numbers;
        System.Func<int, bool> t9 = (int n) =>
        {
            return (n > 1);
        };
        System.Collections.Generic.IEnumerable<int> kept = System.Linq.Enumerable.Where<int>(t6, t9);
        {
            System.Collections.Generic.IEnumerator<int> t10 = mapped.GetEnumerator();
            while (t10.MoveNext())
            {
                int value = t10.Current;
                Console.WriteLine(MistText.Format(((object)value)));
            }
        }
        {
            System.Collections.Generic.IEnumerator<int> t13 = kept.GetEnumerator();
            while (t13.MoveNext())
            {
                int value_1 = t13.Current;
                Console.WriteLine(MistText.Format(((object)value_1)));
            }
        }
    }
}
