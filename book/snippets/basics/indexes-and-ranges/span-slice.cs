#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.Span<int> t1 = stackalloc int[5];
        System.Span<int> buffer = t1;
        System.Span<int> t2 = buffer;
        t2[0] = 10;
        System.Span<int> t3 = buffer;
        t3[1] = 20;
        System.Span<int> t4 = buffer;
        t4[2] = 30;
        System.Span<int> t5 = buffer;
        t5[3] = 40;
        System.Span<int> t6 = buffer;
        t6[4] = 50;
        System.Span<int> t7 = buffer;
        System.Span<int> view = t7[new System.Range(new System.Index(1, false), new System.Index(4, false))];
        Console.WriteLine(("viewLength=" + MistText.Format(view.Length)));
        System.Span<int> t14 = view;
        Console.WriteLine(("view0=" + MistText.Format(t14[0])));
        System.Span<int> t18 = view;
        t18[0] = 99;
        System.Span<int> t19 = buffer;
        Console.WriteLine(("buffer1=" + MistText.Format(t19[1])));
        return 0;
    }
}
