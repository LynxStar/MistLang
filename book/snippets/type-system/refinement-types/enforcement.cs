#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Admit(int userInput)
    {
        int validAge = default(int);
        {
            int t1 = userInput;
            bool t3;
            if ((t1 >= 18))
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
                Console.WriteLine(("Valid adult age: " + MistText.Format(validAge)));
            }
            else
            {
                Console.WriteLine("Not an adult age");
            }
        }
    }
    public static void Main(string[] args)
    {
        int known = ((int)20);
        Program.Admit(25);
        Program.Admit(10);
    }
}
