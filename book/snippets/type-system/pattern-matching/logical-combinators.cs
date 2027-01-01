#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int temperature = 72;
        int t1 = temperature;
        if (((t1 >= 60) && (t1 <= 80)))
        {
            Console.WriteLine((("Temperature " + MistText.Format(temperature)) + " is comfortable"));
        }
        int value = 15;
        int t8 = value;
        if (((t8 < 0) || (t8 > 10)))
        {
            Console.WriteLine((("Value " + MistText.Format(value)) + " is outside 0-10 range"));
        }
    }
}
