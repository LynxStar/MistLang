#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.Span<int> t1 = stackalloc int[4];
        System.Span<int> buffer = t1;
        System.Span<int> t2 = buffer;
        t2[0] = 10;
        System.Span<int> t3 = buffer;
        t3[1] = 20;
        System.Span<int> t4 = buffer;
        t4[2] = 30;
        System.Span<int> t5 = buffer;
        t5[3] = 40;
        Console.WriteLine(("Length=" + MistText.Format(buffer.Length)));
        System.Span<int> t9 = buffer;
        Console.WriteLine(("buffer[0]=" + MistText.Format(t9[0])));
        System.Span<int> t13 = buffer;
        Console.WriteLine(("buffer[3]=" + MistText.Format(t13[3])));
        int total = 0;
        {
            System.Span<int> t17 = buffer;
            int t18 = t17.Length;
            int index = 0;
            while ((index < t18))
            {
                int v = t17[index];
                total = (total + v);
                index = (index + 1);
            }
        }
        Console.WriteLine(("total=" + MistText.Format(total)));
        int t26 = ((int)1);
        System.Span<int> mid = buffer.Slice(t26, 2);
        Console.WriteLine(("mid.Length=" + MistText.Format(mid.Length)));
        System.Span<int> t30 = mid;
        Console.WriteLine(("mid[0]=" + MistText.Format(t30[0])));
        System.Span<int> t34 = mid;
        t34[0] = 99;
        System.Span<int> t35 = buffer;
        Console.WriteLine(("buffer[1]=" + MistText.Format(t35[1])));
        return 0;
    }
}
