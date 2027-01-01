#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Narrow(int x)
    {
        if ((x >= 18))
        {
            int narrowed = x;
            Console.WriteLine(("Narrowed to AdultAge: " + MistText.Format(narrowed)));
        }
    }
    public static void Validate(int userInput)
    {
        int validAge = default(int);
        {
            int t1 = userInput;
            bool t3;
            if ((t1 >= 21))
            {
                validAge = t1;
                t3 = true;
            }
            else
            {
                t3 = false;
            }
            if (t3)
            {
                Console.WriteLine(("Valid drinking age: " + MistText.Format(validAge)));
            }
        }
    }
    public static void Main(string[] args)
    {
        Program.Narrow(25);
        Program.Validate(21);
        int age = ((int)30);
        int baseValue = age;
        Console.WriteLine(("Widened to int: " + MistText.Format(baseValue)));
    }
}
