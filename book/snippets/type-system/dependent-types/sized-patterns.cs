#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static string Describe(object value)
    {
        int[] three = default(int[]);
        int[] other = default(int[]);
        object t1 = value;
        string t2;
        bool t4 = ((((object)t1) is int[]) && (((int[])((object)t1)).Length == 3));
        if (t4)
        {
            three = ((int[])((object)t1));
            t2 = ("three elements, first " + MistText.Format(three[0]));
        }
        else
        {
            bool t13 = (((object)t1) is int[]);
            if (t13)
            {
                other = ((int[])((object)t1));
                t2 = "an array of another length";
            }
            else
            {
                t2 = "not an int array";
            }
        }
        return t2;
    }
    public static void Main(string[] args)
    {
        int[] t1 = new int[5];
        object five = ((object)t1);
        int[] three = default(int[]);
        {
            object t2 = five;
            bool t4 = ((((object)t2) is int[]) && (((int[])((object)t2)).Length == 3));
            if (t4)
            {
                three = ((int[])((object)t2));
                Console.WriteLine(("matched " + MistText.Format(three.Length)));
            }
            else
            {
                Console.WriteLine("five elements are not an int[3]");
            }
        }
        int[] t12 = new int[3];
        Console.WriteLine(Program.Describe(((object)t12)));
        Console.WriteLine(Program.Describe(five));
    }
}
