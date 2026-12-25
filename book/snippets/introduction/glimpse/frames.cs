using Standard;

namespace Audio;

public class Program
{
    public static void Copy(int __N, int[] input, int[] output)
    {
        for (int i = 0; i < __N; i++)
        {
            output[i] = input[i];
        }
    }

    public static void Process(int count)
    {
        if (count < 1 || count > 64)
        {
            return;
        }
        int[] source = new int[count];
        int[] target = new int[count];
        source[count - 1] = 42;
        Copy(source.Length, source, target);
        System.Console.WriteLine(target[count - 1].ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void Main()
    {
        int[] left = new int[] { 12, 34 };
        int[] right = new int[2];
        Copy(2, left, right);
        System.Console.WriteLine(right[1].ToString(System.Globalization.CultureInfo.InvariantCulture));
        Process(8);
        Process(0);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
