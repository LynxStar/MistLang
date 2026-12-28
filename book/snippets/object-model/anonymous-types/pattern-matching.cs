#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        object point = new { X = 5, Y = 10 };
        int x = default(int);
        int y = default(int);
        {
            object t1 = point;
            x = ((int)t1.GetType().GetProperty("X").GetValue(t1));
            y = ((int)t1.GetType().GetProperty("Y").GetValue(t1));
            if (true)
            {
                string t4 = MistText.Format(x);
                string t5 = MistText.Format(y);
                Console.WriteLine(((("Matched: X=" + t4) + " Y=") + t5));
            }
        }
        object status = new { Code = 200, Message = "OK" };
        object t9 = status;
        if ((((int)t9.GetType().GetProperty("Code").GetValue(t9)) == 200))
        {
            object t12 = status;
            Console.WriteLine(("Success: " + ((string)t12.GetType().GetProperty("Message").GetValue(t12))));
        }
    }
}
