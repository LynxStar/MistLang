#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        Console.WriteLine(Describe(3));
        string Describe(int n)
        {
            if (IsEven(n))
            {
                return (MistText.Format(n) + " is even");
            }
            return (MistText.Format(n) + " is odd");
        }
        bool IsEven(int n_1)
        {
            return ((n_1 % 2) == 0);
        }
        int calls = 0;
        void Count()
        {
            calls = (calls + 1);
        }
        Count();
        Count();
        Console.WriteLine(("calls=" + MistText.Format(calls)));
        int Square(int x)
        {
            return (x * x);
        }
        Console.WriteLine(MistText.Format(((object)Square(7))));
    }
}
