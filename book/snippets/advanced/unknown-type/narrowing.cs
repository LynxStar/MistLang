#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        object maybeInt = ((object)17);
        int narrowed = default(int);
        {
            object t1 = maybeInt;
            bool t2 = (((object)t1) is int);
            if (t2)
            {
                narrowed = ((int)((object)t1));
                int doubled = (narrowed + narrowed);
                Console.WriteLine(("narrowed int doubled: " + MistText.Format(doubled)));
            }
        }
    }
}
