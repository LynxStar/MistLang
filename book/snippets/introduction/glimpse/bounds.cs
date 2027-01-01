#nullable enable annotations
using Console = System.Console;
namespace Windows;
public class Program
{
    public static int At(int[] data, int i)
    {
        return data[i];
    }
    public static void Last(int[] data)
    {
        if ((data.Length > 0))
        {
            int last = Program.At(data, (data.Length - 1));
            Console.WriteLine(MistText.Format(((object)last)));
        }
    }
    public static void Main()
    {
        int[] t1 = new int[3];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        int[] data = t1;
        Program.Last(data);
        int[] t3 = new int[0];
        Program.Last(t3);
    }
}
