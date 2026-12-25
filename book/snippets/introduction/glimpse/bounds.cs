using Standard;

namespace Windows;

public class Program
{
    public static int At(int[] data, int i)
    {
        return data[i];
    }

    public static void Last(int[] data)
    {
        if (data.Length > 0)
        {
            int last = At(data, data.Length - 1);
            System.Console.WriteLine(last.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public static void Main()
    {
        int[] data = new int[] { 10, 20, 30 };
        Last(data);
        Last(new int[0]);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
