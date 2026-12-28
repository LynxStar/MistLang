#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        object box = ((object)new { X = 10, Y = 20 });
        object t2 = box;
        Console.WriteLine(("box is object: " + MistText.Format(true)));
        object x = default(object);
        object y = default(object);
        {
            object t5 = box;
            bool t7;
            if (((t5 is not null) && (t5.GetType().GetProperty("X") is not null)))
            {
                x = ((object)t5.GetType().GetProperty("X").GetValue(t5));
                bool t10;
                if (((t5 is not null) && (t5.GetType().GetProperty("Y") is not null)))
                {
                    y = ((object)t5.GetType().GetProperty("Y").GetValue(t5));
                    t10 = true;
                }
                else
                {
                    t10 = false;
                }
                t7 = t10;
            }
            else
            {
                t7 = false;
            }
            if (t7)
            {
                string t12 = MistText.Format(x);
                string t13 = MistText.Format(y);
                Console.WriteLine(((("X=" + t12) + " Y=") + t13));
            }
        }
    }
}
