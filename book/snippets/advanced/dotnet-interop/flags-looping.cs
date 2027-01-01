#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.IO.FileAccess access = System.IO.FileAccess.ReadWrite;
        {
            System.IO.FileAccess t1 = access;
            int index = 0;
            while (true)
            {
                System.IO.FileAccess t2;
                if ((index == 0))
                {
                    t2 = System.IO.FileAccess.Read;
                }
                else
                {
                    if ((index == 1))
                    {
                        t2 = System.IO.FileAccess.Write;
                    }
                    else
                    {
                        break;
                    }
                }
                index = (index + 1);
                bool t9 = object.Equals((t1 & t2), t2);
                System.IO.FileAccess one = t2;
                if (t9)
                {
                    Console.WriteLine(MistText.Format(one));
                }
            }
        }
    }
}
