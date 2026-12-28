#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] numbers = new int[3];
        numbers[0] = 10;
        numbers[1] = 20;
        numbers[2] = 30;
        {
            int[] t4 = numbers;
            int t5 = t4.Length;
            int index = 0;
            while ((index < t5))
            {
                int n = t4[index];
                Console.WriteLine(("Element: " + MistText.Format(n)));
                index = (index + 1);
            }
        }
    }
}
