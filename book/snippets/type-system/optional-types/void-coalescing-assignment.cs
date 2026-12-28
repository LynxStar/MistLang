#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Nullable<int> x = default(System.Nullable<int>);
        System.Nullable<int> t1 = x;
        if ((!t1.HasValue))
        {
            x = new System.Nullable<int>(100);
        }
        int narrowed = x.Value;
        Console.WriteLine(("x=" + MistText.Format(x.Value)));
        Console.WriteLine(("narrowed=" + MistText.Format(narrowed)));
    }
}
