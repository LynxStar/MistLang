#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int[] t1 = new int[5];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        t1[3] = 40;
        t1[4] = 50;
        int[] numbers = t1;
        int last = numbers[new System.Index(1, true)];
        int secondToLast = numbers[new System.Index(2, true)];
        Console.WriteLine(("last=" + MistText.Format(last)));
        Console.WriteLine(("secondToLast=" + MistText.Format(secondToLast)));
        return 0;
    }
}
